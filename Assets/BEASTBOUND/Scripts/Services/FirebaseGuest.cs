using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using Beastbound.Core;

namespace Beastbound.Services
{
    // Firebase Authentication + Realtime Database REST. No service-account secret belongs in a game build.
    public sealed class FirebaseGuest : MonoBehaviour
    {
        [Serializable] private class Config { public string apiKey; public string databaseUrl; }
        [Serializable] private class Auth { public string idToken, refreshToken, localId; }
        [Serializable] private class Refresh { public string id_token, refresh_token, user_id; }
        private Config config;
        private string token, uid;
        private float expires;
        private string pending;
        private bool saving;
        private const string RefreshKey = "beastbound_firebase_refresh";
        private string accountRefreshKey = RefreshKey;
        public bool HasSavedGuest(bool secondGuest = false) => !string.IsNullOrEmpty(PlayerPrefs.GetString(secondGuest ? RefreshKey + "_second" : RefreshKey, ""));
        public bool Configured => config != null && !string.IsNullOrWhiteSpace(config.apiKey) && !string.IsNullOrWhiteSpace(config.databaseUrl);
        public string Status { get; private set; } = "서버 설정 없음";
        private void Awake()
        {
            var asset = Resources.Load<TextAsset>("FirebaseConfig");
            if (asset != null) try { config = JsonUtility.FromJson<Config>(asset.text); } catch (Exception) { config = null; }
        }
        public string Uid => uid;
        public bool SignedIn => Configured && !string.IsNullOrEmpty(uid) && !string.IsNullOrEmpty(token);

        /// <summary>Realtime Database REST call for shared data such as duel rooms. Failure gives the HTTP code
        /// (401 = refused by the database rules, 0 = no connection).</summary>
        public IEnumerator Database(string path, string method, string body, Action<string> success, Action<long, string> failure)
        {
            if (!SignedIn) { failure(0, "서버 로그인 필요"); yield break; }
            string error = null;
            if (Time.realtimeSinceStartup >= expires) yield return Authenticate(e => error = e);
            if (error != null) { failure(0, error); yield break; }
            string url = config.databaseUrl.TrimEnd('/') + "/" + path + ".json?auth=" + UnityWebRequest.EscapeURL(token);
            using var request = new UnityWebRequest(url, method);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.timeout = 10;
            if (body != null) { request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)); request.SetRequestHeader("Content-Type", "application/json"); }
            yield return request.SendWebRequest();
            if (request.result == UnityWebRequest.Result.Success) success(request.downloadHandler.text);
            else failure(request.responseCode, "서버 요청 실패 (" + request.responseCode + ")");
        }

        private IEnumerator Request(string url, string method, string body, string type, Action<string> success, Action<string> failure)
        {
            using var request = new UnityWebRequest(url, method);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.timeout = 15;
            if (body != null) { request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)); request.SetRequestHeader("Content-Type", type); }
            yield return request.SendWebRequest();
            if (request.result == UnityWebRequest.Result.Success) success(request.downloadHandler.text);
            else failure("서버 요청 실패 (" + request.responseCode + ")");
        }
        private IEnumerator Authenticate(Action<string> fail)
        {
            var refresh = PlayerPrefs.GetString(accountRefreshKey, "");
            string error = null;
            if (refresh.Length > 0)
            {
                yield return Request("https://securetoken.googleapis.com/v1/token?key=" + UnityWebRequest.EscapeURL(config.apiKey), "POST", "grant_type=refresh_token&refresh_token=" + UnityWebRequest.EscapeURL(refresh), "application/x-www-form-urlencoded", raw => {
                    var a = JsonUtility.FromJson<Refresh>(raw); token = a.id_token; uid = a.user_id; StoreRefresh(a.refresh_token);
                }, e => error = e);
            }
            else
            {
                yield return Request("https://identitytoolkit.googleapis.com/v1/accounts:signUp?key=" + UnityWebRequest.EscapeURL(config.apiKey), "POST", "{\"returnSecureToken\":true}", "application/json", raw => {
                    var a = JsonUtility.FromJson<Auth>(raw); token = a.idToken; uid = a.localId; StoreRefresh(a.refreshToken);
                }, e => error = e);
            }
            if (error != null || string.IsNullOrEmpty(token) || string.IsNullOrEmpty(uid)) { fail(error ?? "인증 응답 오류"); yield break; }
            expires = Time.realtimeSinceStartup + 3000;
        }
        private void StoreRefresh(string refresh) { if (!string.IsNullOrEmpty(refresh)) { PlayerPrefs.SetString(accountRefreshKey, refresh); PlayerPrefs.Save(); } }
        private string ProfileUrl => config.databaseUrl.TrimEnd('/') + "/players/" + uid + ".json?auth=" + UnityWebRequest.EscapeURL(token);
        public IEnumerator Login(Action<PlayerRoster> success, Action<string> failure, bool secondGuest = false)
        {
            if (!Configured) { failure("Firebase 설정 없음"); yield break; }
            accountRefreshKey = secondGuest ? RefreshKey + "_second" : RefreshKey;
            Status = "계정 연결 중"; string error = null;
            yield return Authenticate(e => error = e);
            if (error != null) { Status = error; failure(error); yield break; }
            string raw = null;
            yield return Request(ProfileUrl, "GET", null, null, v => raw = v, e => error = e);
            if (error != null) { Status = error; failure(error); yield break; }
            PlayerRoster profile = raw == "null" ? PlayerRoster.NewGame() : JsonUtility.FromJson<PlayerRoster>(raw);
            profile?.UpgradeLegacyCollection();
            if (profile == null || !profile.IsValidProfile) { failure("서버 프로필 오류"); yield break; }
            if (profile.owned == null) profile.owned = new System.Collections.Generic.List<string>();
            if (profile.party == null) profile.party = new System.Collections.Generic.List<string>();
            profile.guestId = uid; Status = "서버 연결 완료"; success(profile);
        }
        public void Save(PlayerRoster profile)
        {
            if (!Configured || string.IsNullOrEmpty(uid) || profile.guestId != uid) return;
            pending = JsonUtility.ToJson(profile);
            if (!saving) StartCoroutine(Flush());
        }
        private IEnumerator Flush()
        {
            saving = true;
            while (pending != null)
            {
                string data = pending; pending = null; string error = null;
                if (Time.realtimeSinceStartup >= expires) yield return Authenticate(e => error = e);
                if (error == null) yield return Request(ProfileUrl, "PUT", data, "application/json", _ => {}, e => error = e);
                if (error != null) { Status = error + " · 저장 재시도 대기"; if (pending == null) pending = data; yield return new WaitForSecondsRealtime(8); }
                else Status = "서버 저장 완료";
            }
            saving = false;
        }
    }
}
