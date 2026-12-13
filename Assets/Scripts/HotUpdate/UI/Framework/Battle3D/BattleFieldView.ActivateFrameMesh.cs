using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SynergyUI
{
    /// <summary>
    /// BattleFieldView·发动演出的透明卡框网格：沿圆角矩形玻璃轨挤半椭圆截面的纯几何构建
    /// （BuildActivateFrameMesh，按尺寸缓存）。卡框的生成/逐帧推进/销毁与发动演出流程在 BattleFieldView.ActivateFx.cs。
    /// </summary>
    public sealed partial class BattleFieldView
    {
        // ---------------------------------------------------------------- 玻璃轨网格

        private const int FrameArcSegments = 6;     // 每个圆角的弧段数

        private const int FrameEdgeSegments = 2;    // 每条直边的段数

        private const int FrameProfileSegments = 6; // 截面（半椭圆）段数

        /// <summary>透明卡框网格：沿圆角矩形卡边框扫掠的半椭圆截面玻璃轨（XZ 平放、Y 向上，单位=世界
        /// 单位）。外沿贴卡边框（半宽 w/2、半高 h/2、圆角 cornerR），截面宽 band、高 thick；法线=椭圆
        /// 法线（连续，硬边不出折角）——真玻璃 shader（Tide/BattleActivateGlass）靠它算折射/菲涅耳/高光。
        /// 底面敞开（贴着卡面看不见）；两端沿轮廓闭合无需端盖。uv.x=沿边框周向 0..1（光谱铺开用）。
        /// 同一份三角形铺成两个子网格：材质槽 0=背面材质（Cull Front）、槽 1=正面材质（Cull Back）——
        /// 先背后正的实心玻璃层次（绕序=Unity 正面口径：从法线一侧看顺时针，与内置 Quad 同向，2026-12-13 普查 384/384）。</summary>
        private static Mesh BuildActivateFrameMesh(float w, float h, float band, float thick, float cornerR)
        {
            // ① 外轮廓采样：点 / 外法线 / 累计长度（圆角矩形：4 段圆弧 + 4 条直边）
            float a = w * 0.5f, b = h * 0.5f;
            float r = Mathf.Clamp(cornerR, 0f, Mathf.Min(a, b) - 1e-4f);
            float cx = a - r, cz = b - r; // 四个圆角圆心的半距
            var centers = new[]
            {
                new Vector2(cx, cz), new Vector2(-cx, cz), new Vector2(-cx, -cz), new Vector2(cx, -cz),
            };
            int samples = 4 * (FrameArcSegments + FrameEdgeSegments);
            var pts = new Vector2[samples + 1];   // 末位=闭合重复首采样（uv 接缝）
            var nrm = new Vector2[samples + 1];
            var cum = new float[samples + 1];
            int n = 0;
            for (int c = 0; c < 4; c++)
            {
                for (int k = 0; k < FrameArcSegments; k++)
                {
                    float rad = (c * 90f + 90f * k / FrameArcSegments) * Mathf.Deg2Rad;
                    var d = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
                    pts[n] = centers[c] + d * r;
                    nrm[n] = d;
                    n++;
                }
                // 本圆角收尾处到下一圆角起点之间的直边
                float endRad = (c + 1) * 90f * Mathf.Deg2Rad;
                var nd = new Vector2(Mathf.Cos(endRad), Mathf.Sin(endRad));
                Vector2 from = centers[c] + nd * r;
                Vector2 to = centers[(c + 1) % 4] + nd * r;
                for (int j = 0; j < FrameEdgeSegments; j++)
                {
                    pts[n] = Vector2.Lerp(from, to, (float)j / FrameEdgeSegments);
                    nrm[n] = nd;
                    n++;
                }
            }
            pts[samples] = pts[0];
            nrm[samples] = nrm[0];
            for (int i = 1; i <= samples; i++) cum[i] = cum[i - 1] + Vector2.Distance(pts[i - 1], pts[i]);
            float total = Mathf.Max(1e-6f, cum[samples]);

            // ② 沿轮廓扫掠半椭圆截面：φ=0 外沿（法线朝外水平）→ π/2 顶（朝上）→ π 内沿（朝内水平）
            int rows = FrameProfileSegments + 1, cols = samples + 1;
            var verts = new Vector3[rows * cols];
            var norms = new Vector3[verts.Length];
            var uvs = new Vector2[verts.Length];
            float halfBand = Mathf.Max(1e-5f, band * 0.5f);
            float hgt = Mathf.Max(1e-5f, thick);
            for (int i = 0; i < cols; i++)
            {
                Vector2 p = pts[i], d = nrm[i];
                float u = cum[i] / total;
                for (int k = 0; k < rows; k++)
                {
                    float phi = Mathf.PI * k / FrameProfileSegments;
                    float cos = Mathf.Cos(phi), sin = Mathf.Sin(phi);
                    float across = halfBand * cos - halfBand; // 相对外沿：0=外沿，-band=内沿
                    int idx = i * rows + k;
                    verts[idx] = new Vector3(p.x + d.x * across, hgt * sin, p.y + d.y * across);
                    norms[idx] = new Vector3(d.x * cos / halfBand, sin / hgt, d.y * cos / halfBand).normalized;
                    uvs[idx] = new Vector2(u, (float)k / FrameProfileSegments);
                }
            }

            // ③ 三角面：绕序按「几何法向与顶点法线同向」定（Unity 正面=从法线一侧看顺时针）；退化面跳过
            var tris = new List<int>(samples * FrameProfileSegments * 6);
            for (int i = 0; i < samples; i++)
                for (int k = 0; k < FrameProfileSegments; k++)
                {
                    int a0 = i * rows + k, b0 = a0 + 1, c0 = a0 + rows, d0 = c0 + 1; // (i,k) (i,k+1) (i+1,k) (i+1,k+1)
                    PushFrameTri(tris, verts, norms, a0, b0, c0);
                    PushFrameTri(tris, verts, norms, b0, d0, c0);
                }

            var mesh = new Mesh { name = "BattleActivateFrame" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 2; // 槽 0=背面材质、槽 1=正面材质（同一份三角形，见方法注）
            mesh.SetTriangles(tris, 0);
            mesh.SetTriangles(tris, 1);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void PushFrameTri(List<int> tris, Vector3[] verts, Vector3[] norms, int v0, int v1, int v2)
        {
            var geo = Vector3.Cross(verts[v1] - verts[v0], verts[v2] - verts[v0]);
            if (geo.sqrMagnitude < 1e-14f) return; // 退化（尖角处重合点）
            bool front = Vector3.Dot(geo, norms[v0] + norms[v1] + norms[v2]) > 0f;
            tris.Add(v0);
            tris.Add(front ? v1 : v2);
            tris.Add(front ? v2 : v1);
        }
    }
}
