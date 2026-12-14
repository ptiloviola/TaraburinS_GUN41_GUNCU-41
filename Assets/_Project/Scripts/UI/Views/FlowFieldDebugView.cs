using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.UI.Views
{
    public struct FlowFieldDebugLine
    {
        public Vector3 Start;
        public Vector3 End;
        public Color Color;
    }

    public sealed class FlowFieldDebugView : MonoBehaviour
    {
        private readonly List<FlowFieldDebugLine> _lines = new List<FlowFieldDebugLine>(8192);
        private Material _lineMaterial;
        private bool _isVisible;

        public bool IsVisible => _isVisible;

        public void SetVisible(bool visible)
        {
            _isVisible = visible;
            if (!visible)
            {
                _lines.Clear();
            }
        }

        public void ToggleVisible()
        {
            SetVisible(!_isVisible);
        }

        public void ClearLines()
        {
            _lines.Clear();
        }

        public void AddLine(Vector3 start, Vector3 end, Color color)
        {
            _lines.Add(new FlowFieldDebugLine
            {
                Start = start,
                End = end,
                Color = color
            });
        }

        public void AddArrow(Vector3 origin, Vector3 directionXZ, float length, Color color)
        {
            Vector3 tip = origin + directionXZ * length;
            AddLine(origin, tip, color);

            float headLen = length * 0.34f;
            Vector3 back = -directionXZ * headLen;
            Vector3 perp = new Vector3(-directionXZ.z, 0f, directionXZ.x) * (headLen * 0.55f);
            AddLine(tip, tip + back + perp, color);
            AddLine(tip, tip + back - perp, color);
        }

        public void AddSquareXZ(Vector3 center, float halfSize, Color color)
        {
            Vector3 p0 = new Vector3(center.x - halfSize, center.y, center.z - halfSize);
            Vector3 p1 = new Vector3(center.x + halfSize, center.y, center.z - halfSize);
            Vector3 p2 = new Vector3(center.x + halfSize, center.y, center.z + halfSize);
            Vector3 p3 = new Vector3(center.x - halfSize, center.y, center.z + halfSize);
            AddLine(p0, p1, color);
            AddLine(p1, p2, color);
            AddLine(p2, p3, color);
            AddLine(p3, p0, color);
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
            if (!_isVisible || _lines.Count == 0)
            {
                return;
            }

            EnsureLineMaterial();
            if (_lineMaterial == null)
            {
                return;
            }

            _lineMaterial.SetPass(0);
            GL.PushMatrix();
            GL.MultMatrix(Matrix4x4.identity);
            GL.Begin(GL.LINES);

            int count = _lines.Count;
            for (int i = 0; i < count; i++)
            {
                FlowFieldDebugLine line = _lines[i];
                GL.Color(line.Color);
                GL.Vertex(line.Start);
                GL.Vertex(line.End);
            }

            GL.End();
            GL.PopMatrix();
        }

        private void EnsureLineMaterial()
        {
            if (_lineMaterial != null)
            {
                return;
            }

            Shader shader = Shader.Find("Hidden/Internal-Colored");
            if (shader == null)
            {
                return;
            }

            _lineMaterial = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            _lineMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            _lineMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            _lineMaterial.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            _lineMaterial.SetInt("_ZWrite", 0);
        }
    }
}
