using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Beastbound.Combat;
using Beastbound.Core;
using Beastbound.Creatures;

namespace Beastbound.Services
{
    public enum DuelState { Idle, Creating, Waiting, Joining, Playing, Finished, Failed }
    public enum DuelStep { None, Applied, Ended }

    [Serializable] public sealed class DuelParty { public List<OwnedCreature> members = new List<OwnedCreature>(); }
    [Serializable] public sealed class DuelJoin { public string uid; public DuelParty party; }
    [Serializable] public sealed class DuelRoomData { public string host; public DuelParty hostParty; public DuelJoin join; public int version; }
    [Serializable] public sealed class DuelMove { public string uid; public int action; public int team; public int slot; public int check; }

    /// <summary>
    /// Room-code friendly match. The host makes a room, a friend joins with the code, and both screens
    /// replay the same move list (duels/{code}/moves/0, 1, 2 ...). Each client writes only its own turns,
    /// checks every received move against the turn order, and compares a state checksum after it.
    /// </summary>
    public sealed class DuelRoom : MonoBehaviour
    {
        public const int ForfeitAction = 9;
        public const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        public const int CodeLength = 5;
        private const float PollSeconds = .8f;

        private FirebaseGuest server;
        private string myUid, opponentUid;
        private int nextIndex;
        private DuelMove incoming;
        private DuelMove outgoing;
        private int outgoingIndex;
        private bool forfeitPending;

        public DuelState State { get; private set; }
        public string Code { get; private set; } = "";
        public bool IsHost { get; private set; }
        public string Status { get; private set; } = "";
        public BattleSession Battle { get; private set; }
        public bool Won { get; private set; }
        public string EndReason { get; private set; } = "";
        public bool Desynced { get; private set; }
        /// <summary>Increases whenever State or Status changes, so the UI knows when to redraw.</summary>
        public int Revision { get; private set; }
        /// <summary>Battlefield art index (0-11), picked from the room code so both players see the same arena.</summary>
        public int Arena => string.IsNullOrEmpty(Code) ? 0 : Code.Sum(c => (int)c) % 12;
        public bool CanTypeCode => State == DuelState.Idle || State == DuelState.Failed || State == DuelState.Finished;
        /// <summary>A finished match may still be uploading its last move or a forfeit. Don't start another until it is done.</summary>
        public bool Busy => outgoing != null || forfeitPending;

        public void Init(FirebaseGuest guest) { server = guest; }

        public void ResetRoom()
        {
            StopAllCoroutines();
            Battle = null; incoming = null; outgoing = null; forfeitPending = false;
            nextIndex = 0; Won = false; Desynced = false; EndReason = ""; Code = "";
            SetState(DuelState.Idle, "");
        }

        private void SetState(DuelState state, string status)
        {
            State = state; Status = status; Revision++;
        }

        private string RoomPath => "duels/" + Code;
        private string MovePath(int index) => RoomPath + "/moves/" + index;

        private static DuelParty Snapshot(PlayerRoster roster)
        {
            var party = new DuelParty();
            foreach (var id in roster.party)
            {
                var creature = roster.FindIndividual(id);
                if (creature != null) party.members.Add(JsonUtility.FromJson<OwnedCreature>(JsonUtility.ToJson(creature)));
            }
            return party;
        }

        private static bool ValidParty(DuelParty party) =>
            party?.members != null && party.members.Count >= 1 && party.members.Count <= 3 &&
            party.members.All(m => m != null && !string.IsNullOrEmpty(m.id) && CreatureCatalog.TryGet(m.speciesId, out _)) &&
            party.members.Select(m => m.id).Distinct().Count() == party.members.Count;

        // ---------- Room setup ----------

        public void Host(PlayerRoster roster)
        {
            if (!CanTypeCode) return;
            if (Busy) { Status = "이전 대전 기록을 보내는 중입니다. 잠시 후 다시 시도하세요."; Revision++; return; }
            ResetRoom();
            if (server == null || !server.SignedIn) { SetState(DuelState.Failed, "서버 게스트 로그인이 필요합니다."); return; }
            if (!roster.CanBattle) { SetState(DuelState.Failed, "파티를 먼저 편성하세요."); return; }
            IsHost = true; myUid = server.Uid;
            StartCoroutine(CreateRoutine(Snapshot(roster)));
        }

        private IEnumerator CreateRoutine(DuelParty party)
        {
            SetState(DuelState.Creating, "방을 만드는 중...");
            string partyJson = JsonUtility.ToJson(party);
            for (int attempt = 0; attempt < 6; attempt++)
            {
                var chars = new char[CodeLength];
                for (int i = 0; i < CodeLength; i++) chars[i] = CodeAlphabet[UnityEngine.Random.Range(0, CodeAlphabet.Length)];
                Code = new string(chars);
                string body = "{\"host\":\"" + myUid + "\",\"version\":1,\"created\":{\".sv\":\"timestamp\"},\"hostParty\":" + partyJson + "}";
                bool ok = false; long code = 0; string error = null;
                yield return server.Database(RoomPath, "PUT", body, _ => ok = true, (c, e) => { code = c; error = e; });
                if (ok)
                {
                    SetState(DuelState.Waiting, "친구에게 방 코드를 알려주세요. 참가를 기다리는 중...");
                    StartCoroutine(WaitForGuest(party));
                    yield break;
                }
                if (code != 401) { Code = ""; SetState(DuelState.Failed, "방을 만들지 못했습니다. " + error); yield break; }
                // 401: that code is already in use (or the rules are missing). Try another code.
            }
            Code = "";
            SetState(DuelState.Failed, "방을 만들지 못했습니다. Firebase 규칙에 duels 항목이 있는지 확인하세요.");
        }

        private IEnumerator WaitForGuest(DuelParty hostParty)
        {
            while (State == DuelState.Waiting)
            {
                string raw = null;
                yield return server.Database(RoomPath + "/join", "GET", null, v => raw = v, (c, e) => { });
                if (!string.IsNullOrEmpty(raw) && raw != "null")
                {
                    DuelJoin join = null;
                    try { join = JsonUtility.FromJson<DuelJoin>(raw); } catch (Exception) { }
                    if (join == null || string.IsNullOrEmpty(join.uid) || !ValidParty(join.party)) { SetState(DuelState.Failed, "참가자의 파티 정보가 올바르지 않습니다."); yield break; }
                    opponentUid = join.uid;
                    Begin(hostParty, join.party);
                    yield break;
                }
                yield return new WaitForSecondsRealtime(1f);
            }
        }

        /// <summary>Host closes a room that nobody has joined yet. The database rules allow deleting only then.</summary>
        public void CancelWaiting()
        {
            if (State != DuelState.Waiting && State != DuelState.Creating) return;
            StopAllCoroutines();
            if (State == DuelState.Waiting && !string.IsNullOrEmpty(Code))
                StartCoroutine(server.Database(RoomPath, "DELETE", null, _ => { }, (c, e) => { }));
            Code = "";
            SetState(DuelState.Idle, "방을 닫았습니다.");
        }

        public void Join(PlayerRoster roster, string code)
        {
            if (!CanTypeCode) return;
            if (Busy) { Status = "이전 대전 기록을 보내는 중입니다. 잠시 후 다시 시도하세요."; Revision++; return; }
            ResetRoom();
            code = (code ?? "").Trim().ToUpperInvariant();
            if (server == null || !server.SignedIn) { SetState(DuelState.Failed, "서버 게스트 로그인이 필요합니다."); return; }
            if (code.Length != CodeLength || code.Any(c => CodeAlphabet.IndexOf(c) < 0)) { SetState(DuelState.Failed, "방 코드는 5자리입니다."); return; }
            if (!roster.CanBattle) { SetState(DuelState.Failed, "파티를 먼저 편성하세요."); return; }
            IsHost = false; myUid = server.Uid; Code = code;
            StartCoroutine(JoinRoutine(Snapshot(roster)));
        }

        private IEnumerator JoinRoutine(DuelParty party)
        {
            SetState(DuelState.Joining, "방에 참가하는 중...");
            string raw = null; string error = null;
            yield return server.Database(RoomPath, "GET", null, v => raw = v, (c, e) => error = e);
            if (error != null) { Fail("방 정보를 읽지 못했습니다. " + error); yield break; }
            DuelRoomData room = null;
            if (!string.IsNullOrEmpty(raw) && raw != "null") try { room = JsonUtility.FromJson<DuelRoomData>(raw); } catch (Exception) { }
            if (room == null || string.IsNullOrEmpty(room.host)) { Fail("해당 코드의 방이 없습니다."); yield break; }
            if (room.host == myUid) { Fail("내가 만든 방에는 참가할 수 없습니다."); yield break; }
            if (room.join != null && !string.IsNullOrEmpty(room.join.uid)) { Fail("이미 대전이 시작된 방입니다."); yield break; }
            if (!ValidParty(room.hostParty)) { Fail("방장의 파티 정보가 올바르지 않습니다."); yield break; }

            string body = "{\"uid\":\"" + myUid + "\",\"party\":" + JsonUtility.ToJson(party) + "}";
            bool ok = false; long code = 0;
            yield return server.Database(RoomPath + "/join", "PUT", body, _ => ok = true, (c, e) => { code = c; error = e; });
            if (!ok) { Fail(code == 401 ? "다른 계약자가 먼저 참가했습니다." : "참가하지 못했습니다. " + error); yield break; }
            opponentUid = room.host;
            Begin(party, room.hostParty);
        }

        private void Fail(string reason)
        {
            StopAllCoroutines();
            outgoing = null; forfeitPending = false;
            // Battle is kept so the battle screen can close cleanly; ResetRoom clears it.
            SetState(DuelState.Failed, reason);
        }

        private void Begin(DuelParty mine, DuelParty theirs)
        {
            try { Battle = new BattleSession(mine.members, theirs.members, IsHost); }
            catch (Exception e) { Fail("대전을 시작하지 못했습니다: " + e.Message); return; }
            nextIndex = 0; incoming = null; outgoing = null;
            SetState(DuelState.Playing, "대전 시작!");
            StartCoroutine(SyncLoop());
        }

        // ---------- Turns ----------

        public bool IsMyTurn => State == DuelState.Playing && Battle != null && Battle.IsPlayerTurn && outgoing == null;

        private IReadOnlyList<Combatant> Team(int team) => (team == 0) == IsHost ? Battle.Allies : Battle.Enemies;

        /// <summary>Plays my move locally right away and queues it for upload.</summary>
        public bool Submit(BattleAction action, Combatant target)
        {
            if (!IsMyTurn || target == null) return false;
            int team = target.IsAlly == IsHost ? 0 : 1;
            int slot = (target.IsAlly ? Battle.Allies : Battle.Enemies).ToList().IndexOf(target);
            if (slot < 0 || !Battle.Act(action, target)) return false;
            outgoing = new DuelMove { uid = myUid, action = action == BattleAction.Skill ? 1 : 0, team = team, slot = slot, check = Battle.StateChecksum() };
            outgoingIndex = nextIndex++;
            if (Battle.Result != BattleResult.InProgress) Finish(Battle.Result == BattleResult.Victory, "");
            return true;
        }

        /// <summary>UI calls this when no animation is playing. Applies the opponent's next move, if one arrived.</summary>
        public DuelStep TakeRemoteMove()
        {
            if (State != DuelState.Playing || incoming == null) return DuelStep.None;
            var move = incoming; incoming = null;
            if (move.action == ForfeitAction)
            {
                nextIndex++;
                Finish(move.uid != myUid, move.uid != myUid ? "상대가 기권했습니다." : "");
                return DuelStep.Ended;
            }
            var actor = Battle.Current;
            string expected = actor == null ? null : actor.IsAlly ? myUid : opponentUid;
            if (move.uid != expected || move.uid == myUid) { Fail("상대의 수가 턴 순서와 맞지 않아 대전을 중단했습니다."); return DuelStep.Ended; }
            var team = move.team == 0 || move.team == 1 ? Team(move.team) : null;
            var target = team != null && move.slot >= 0 && move.slot < team.Count ? team[move.slot] : null;
            var action = move.action == 1 ? BattleAction.Skill : BattleAction.Attack;
            if (target == null || (move.action != 0 && move.action != 1) || !Battle.ActCurrent(action, target))
            { Fail("상대가 보낸 수를 적용할 수 없어 대전을 중단했습니다."); return DuelStep.Ended; }
            nextIndex++;
            if (Battle.StateChecksum() != move.check) { Desynced = true; Status = "주의: 양쪽 화면의 전투 상태가 다릅니다."; Revision++; }
            if (Battle.Result != BattleResult.InProgress) Finish(Battle.Result == BattleResult.Victory, "");
            return DuelStep.Applied;
        }

        /// <summary>I leave the match. It counts as a loss; the opponent sees a forfeit.</summary>
        public void Forfeit()
        {
            if (State != DuelState.Playing) return;
            forfeitPending = true;
            Finish(false, "기권했습니다.");
        }

        private void Finish(bool won, string reason)
        {
            Won = won; EndReason = reason;
            SetState(DuelState.Finished, won ? "승리!" : "패배");
            // SyncLoop keeps running until any move or forfeit still waiting is uploaded.
        }

        private IEnumerator SyncLoop()
        {
            int forfeitTries = 0;
            while (State == DuelState.Playing || outgoing != null || forfeitPending)
            {
                if (outgoing != null) { yield return Upload(); continue; }
                if (forfeitPending)
                {
                    if (forfeitTries++ >= 5) { forfeitPending = false; break; }
                    bool ok = false; long code = 0;
                    string body = "{\"uid\":\"" + myUid + "\",\"action\":" + ForfeitAction + ",\"team\":0,\"slot\":0,\"check\":0}";
                    yield return server.Database(MovePath(nextIndex), "PUT", body, _ => ok = true, (c, e) => code = c);
                    if (ok) { forfeitPending = false; break; }
                    if (code == 401) nextIndex++; // that index holds a move I hadn't read; write after it
                    else yield return new WaitForSecondsRealtime(1f);
                    continue;
                }
                if (incoming != null) { yield return null; continue; } // the UI has not shown the last move yet
                string raw = null;
                int index = nextIndex;
                yield return server.Database(MovePath(index), "GET", null, v => raw = v, (c, e) => { });
                if (State == DuelState.Playing && index == nextIndex && incoming == null && !string.IsNullOrEmpty(raw) && raw != "null")
                {
                    DuelMove move = null;
                    try { move = JsonUtility.FromJson<DuelMove>(raw); } catch (Exception) { }
                    if (move != null && !string.IsNullOrEmpty(move.uid)) { incoming = move; continue; }
                }
                yield return new WaitForSecondsRealtime(PollSeconds);
            }
        }

        private IEnumerator Upload()
        {
            var move = outgoing; int index = outgoingIndex;
            string body = JsonUtility.ToJson(move);
            bool ok = false; long code = 0;
            yield return server.Database(MovePath(index), "PUT", body, _ => ok = true, (c, e) => code = c);
            if (ok) { if (outgoing == move) outgoing = null; yield break; }
            // The write failed. Check what is stored at that index before deciding.
            string raw = null;
            yield return server.Database(MovePath(index), "GET", null, v => raw = v, (c, e) => { });
            DuelMove stored = null;
            if (!string.IsNullOrEmpty(raw) && raw != "null") try { stored = JsonUtility.FromJson<DuelMove>(raw); } catch (Exception) { }
            if (stored == null) { yield return new WaitForSecondsRealtime(1.5f); yield break; } // network trouble: retry
            outgoing = null;
            if (stored.uid == move.uid && stored.action == move.action && stored.team == move.team && stored.slot == move.slot) yield break; // it did arrive
            if (stored.action == ForfeitAction && stored.uid != myUid) { Finish(true, "상대가 기권했습니다."); yield break; }
            if (State == DuelState.Playing) Fail("상대가 순서에 맞지 않는 수를 보내 대전을 중단했습니다.");
        }
    }
}
