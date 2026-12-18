using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.UI.Views
{
    public struct HowlWaveDebugSnapshot
    {
        public Vector3 Origin;
        public float CurrentRadius;
        public float MaxRadius;
        public Vector3 TargetEnemyPos;
        public bool HasTargetEnemy;
    }

    /// <summary>
    /// Zero-GC runtime debug gizmo renderer for expanding pack alert howl waves (toggled via F5).
    /// Zero ECS references.
    /// </summary>
    public sealed class HowlWaveDebugView : MonoBehaviour
    {
        private const int RingSegments = 48;
        private const float DrawHeightY = 0.28f;

        private readonly List<HowlWaveDebugSnapshot> _activeWaves = new List<HowlWaveDebugSnapshot>(16);
        private Material _lineMaterial;

        public bool IsVisible { get; private set; }

        public void ToggleVisible()
        {
            IsVisible = !IsVisible;
            if (!IsVisible)
            {
                _activeWaves.Clear();
            }
        }

        public void ClearSnapshots()
        {
            _activeWaves.Clear();
        }

        public void AddSnapshot(in HowlWaveDebugSnapshot snapshot)
        {
            if (IsVisible)
            {
                _activeWaves.Add(snapshot);
            }
        }

        private void OnDestroy()
        {
            if (_lineMaterial != null)
            {
                Destroy(_lineMaterial);
                _lineMaterial = null;
            }
        }

        private void OnRenderObject()
        {
            if (!IsVisible || _activeWaves.Count == 0)
            {
                return;
            }

            EnsureMaterial();
            _lineMaterial.SetPass(0);

            GL.PushMatrix();
            GL.Begin(GL.LINES);

            for (int i = 0; i < _activeWaves.Count; i++)
            {
                HowlWaveDebugSnapshot w = _activeWaves[i];
                float progress = w.MaxRadius > 0.01f ? Mathf.Clamp01(w.CurrentRadius / w.MaxRadius) : 1f;
                float alpha = Mathf.Lerp(0.95f, 0.25f, progress);

                // Expanding sound wave front (bright amber-orange)
                DrawCircleXZ(w.Origin, w.CurrentRadius, new Color(1.0f, 0.68f, 0.12f, alpha), dashed: false);
                // Inner trailing ripple
                if (w.CurrentRadius > 1.8f)
                {
                    DrawCircleXZ(w.Origin, w.CurrentRadius - 1.2f, new Color(1.0f, 0.45f, 0.10f, alpha * 0.45f), dashed: false);
                }

                // Max hearing radius (dashed pale gold)
                DrawCircleXZ(w.Origin, w.MaxRadius, new Color(1.0f, 0.88f, 0.38f, 0.32f), dashed: true);

                // Line from howling wolf to spotted enemy
                if (w.HasTargetEnemy)
                {
                    GL.Color(new Color(1.0f, 0.24f, 0.18f, 0.85f));
                    GL.Vertex3(w.Origin.x, w.Origin.y + DrawHeightY, w.Origin.z);
                    GL.Vertex3(w.TargetEnemyPos.x, w.TargetEnemyPos.y + DrawHeightY, w.TargetEnemyPos.z);
                }
            }

            GL.End();
            GL.PopMatrix();
        }

        private static void DrawCircleXZ(Vector3 center, float radius, Color color, bool dashed)
        {
            if (radius <= 0.05f)
            {
                return;
            }

            GL.Color(color);
            float y = center.y + DrawHeightY;
            float step = (Mathf.PI * 2f) / RingSegments;

            for (int s = 0; s < RingSegments; s++)
            {
                if (dashed && (s % 2 == 1))
                {
                    continue;
                }

                float a0 = s * step;
                float a1 = (s + 1) * step;
                GL.Vertex3(center.x + Mathf.Cos(a0) * radius, y, center.z + Mathf.Sin(a0) * radius);
                GL.Vertex3(center.x + Mathf.Cos(a1) * radius, y, center.z + Mathf.Sin(a1) * radius);
            }
        }

        private void EnsureMaterial()
        {
            if (_lineMaterial != null)
            {
                return;
            }

            Shader shader = Shader.Find("Hidden/Internal-Colored");
            _lineMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            _lineMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            _lineMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            _lineMaterial.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            _lineMaterial.SetInt("_ZWrite", 0);
        }
    }
}
