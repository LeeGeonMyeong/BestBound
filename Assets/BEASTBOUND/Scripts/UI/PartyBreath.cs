using UnityEngine;
using UnityEngine.UI;

namespace Beastbound.UI
{
    // Subdivide the original UI quad so the feet stay still as the chest rises.
    public sealed class PartyBreath : BaseMeshEffect
    {
        public float Breath;
        public override void ModifyMesh(VertexHelper vh)
        {
            if (!IsActive() || vh.currentVertCount != 4) return;
            UIVertex bottom = default, top = default;
            vh.PopulateUIVertex(ref bottom, 0);
            vh.PopulateUIVertex(ref top, 2);
            vh.Clear();
            const int rows = 24;
            for (int row = 0; row <= rows; row++)
            {
                float v = row / (float)rows;
                float lift = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.24f,.69f,v));
                float chest = Mathf.Sin(Mathf.PI * Mathf.InverseLerp(.24f,.88f,v));
                for (int side=0; side<=1; side++)
                {
                    var vert = bottom;
                    vert.position = new Vector3(Mathf.Lerp(bottom.position.x,top.position.x,side)
                        + (side*2-1)*1.9f*chest*Breath,
                        Mathf.Lerp(bottom.position.y,top.position.y,v)+3.6f*Breath*lift,0);
                    vert.uv0 = new Vector4(side==0?bottom.uv0.x:top.uv0.x,Mathf.Lerp(bottom.uv0.y,top.uv0.y,v),0,0);
                    vh.AddVert(vert);
                }
                if(row==0)continue;
                int k=2*row;
                vh.AddTriangle(k-2,k,k+1);vh.AddTriangle(k-2,k+1,k-1);
            }
        }
    }
}
