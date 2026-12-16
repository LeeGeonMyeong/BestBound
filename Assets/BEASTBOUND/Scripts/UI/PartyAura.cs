using Beastbound.Creatures;
using UnityEngine;
using UnityEngine.UI;

namespace Beastbound.UI
{
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class PartyAura : Graphic
    {
        public Element Kind;
        public PartyBreath Body;
        private float tick, clock;
        private const float Tau = Mathf.PI*2;
        private static readonly Color GoldLight = new Color(1,.84f,.45f);
        private static Color Alpha(Color c,float a){c.a=Mathf.Clamp01(a);return c;}
        private void Update()
        {
            tick+=Time.unscaledDeltaTime;
            if(tick<1f/30) return;
            tick%=1f/30;
            clock=Time.unscaledTime;
            if(Body!=null){
                float phase=clock*(Kind==Element.Fire?2.38f:Kind==Element.Water?1.96f:1.78f);
                Body.Breath=.5f+.46f*Mathf.Sin(phase)+.06f*Mathf.Sin(2*phase-.6f);
                Body.GetComponent<Image>().SetVerticesDirty();
            }
            SetVerticesDirty();
        }

        private static Vector2 Point(float a,float x,float y)=>new Vector2(Mathf.Cos(a)*x,Mathf.Sin(a)*y);

        private static void Glow(VertexHelper m,Vector2 p,float x,float y,Color color,int count=16)
        {
            int k=m.currentVertCount;
            m.AddVert(p,color,Vector2.zero);
            for(int j=0;j<count;j++)
                m.AddVert(p+Point(Tau*j/count,x,y),Alpha(color,0),Vector2.zero);
            for(int j=0;j<count;j++)m.AddTriangle(k,k+1+(j+1)%count,k+1+j);
        }

        private static void Arc(VertexHelper m,Vector2 p,float rx,float ry,float start,float span,float width,Color color,int count)
        {
            int k=m.currentVertCount;
            for(int j=0;j<=count;j++){
                float f=(float)j/count,a=start+span*f;
                Color col=Alpha(color,color.a*(span>=Tau?1:Mathf.Sin(Mathf.PI*f)));
                var center=p+Point(a,rx,ry);
                var normal=Point(a,ry,rx).normalized*width*.5f;
                m.AddVert(center-normal,col,Vector2.zero);m.AddVert(center+normal,col,Vector2.zero);
                if(j==0)continue;
                int n=k+2*j;m.AddTriangle(n-2,n,n+1);m.AddTriangle(n-2,n+1,n-1);
            }
        }

        protected override void OnPopulateMesh(VertexHelper m)
        {
            m.Clear();
            float t=clock,pulse=.5f+.5f*Mathf.Sin(t*1.65f);
            bool fire=Kind==Element.Fire, water=Kind==Element.Water;
            Color tint=fire?new Color(1,.29f,.04f):water?new Color(.06f,.76f,1):new Color(.39f,1,.26f);
            Color hot=Color.Lerp(tint,Color.white,.61f);
            Vector2 foot=new Vector2(306,-290);
            Glow(m,foot+Vector2.up*92,202,163,Alpha(tint,.3f+.11f*pulse),56);
            Glow(m,foot,250,42,Alpha(tint,.28f+.18f*pulse),56);
            Glow(m,foot,153,21,Alpha(GoldLight,.42f+.24f*pulse),48);
            Glow(m,foot+Vector2.down*3,115,16,new Color(.08f,.025f,.11f,.51f),40);
            Arc(m,foot,187,29,0,Tau,1.6f,Alpha(GoldLight,.42f+.26f*pulse),112);
            for(int j=0;j<3;j++){
                float a=t*.59f+j*Tau/3;
                Arc(m,foot,187,29,a,1.15f,4,Alpha(GoldLight,.64f),32);
                Arc(m,foot,161,24,-a,1.66f,2.6f,Alpha(hot,.82f),32);
                Vector2 light=foot+Point(a+.55f,187,29);
                Glow(m,light,21,9,Alpha(GoldLight,.85f));Glow(m,light,3,6,Color.white);
            }
            for(int j=0;j<36;j++){
                float seed=j*2.39996f;
                float u=Mathf.Repeat(t*(fire?.39f:water?.225f:.18f)*(1+.23f*Mathf.Sin(seed))+j*.618034f,1);
                float fade=Mathf.Sin(Mathf.PI*u);
                float side=j%2==0?1:-1;
                float radius=93+68*(.5f+.5f*Mathf.Cos(seed));
                float drift=Mathf.Sin(seed+u*(fire?13:6))*(fire?11:20);
                Vector2 pos=foot+new Vector2(side*radius+drift,u*(182+65*Mathf.Sin(seed*3))-5);
                float s=2.8f+1.6f*Mathf.Cos(seed*5);
                Glow(m,pos,4*s,4*s,Alpha(tint,.55f*fade));
                if(fire){
                    Glow(m,pos,s*.87f,s*2.4f,Alpha(GoldLight,fade));
                    Glow(m,pos,s*.52f,s,Alpha(Color.white,fade));
                }else if(water){
                    Arc(m,pos,s*1.55f,s*1.55f,0,Tau,1.25f,Alpha(hot,.88f*fade),16);
                    Glow(m,pos+new Vector2(-s*.55f,s*.72f),s*.64f,s*.64f,Alpha(Color.white,fade));
                }else{
                    var axis=Point(seed+u*5,s*1.85f,s*1.85f);
                    var wing=new Vector2(-axis.y,axis.x)*.43f;
                    int k=m.currentVertCount;
                    m.AddVert(pos-axis,Alpha(tint,fade),Vector2.zero);
                    m.AddVert(pos+wing,Alpha(hot,fade),Vector2.zero);
                    m.AddVert(pos+axis,Alpha(GoldLight,fade),Vector2.zero);
                    m.AddVert(pos-wing,Alpha(tint,fade),Vector2.zero);
                    m.AddTriangle(k,k+1,k+2);m.AddTriangle(k,k+2,k+3);
                }
            }
        }
    }
}
