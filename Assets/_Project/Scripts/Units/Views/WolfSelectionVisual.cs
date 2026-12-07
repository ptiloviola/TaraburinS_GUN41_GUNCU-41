using UnityEngine;
using UnityEngine.Rendering;

namespace WolfPack.Units
{
    public sealed class WolfSelectionVisual : MonoBehaviour
    {
        private const int RingSegments = 32;

        private static Mesh _sharedRingMesh;
        private static float _sharedMeshRadius;
        private static float _sharedMeshWidth;

        [SerializeField] private GameObject _selectionRing;
        [SerializeField] private LineRenderer _ringLineRenderer;
        [SerializeField] private float _ringRadius = 1.08f;
        [SerializeField] private float _ringWidth = 0.08f;

        private void Awake()
        {
            if (_ringLineRenderer == null)
            {
                return;
            }

            // Replace non-instanced per-wolf LineRenderer with a shared GPU-instanced flat annulus mesh
            // so 200 selected wolves collapse from 200 draw calls into 1 instanced draw call.
            Material ringMaterial = _ringLineRenderer.sharedMaterial;
            GameObject ringGo = _ringLineRenderer.gameObject;
            _ringLineRenderer.enabled = false;

            MeshFilter mf = ringGo.GetComponent<MeshFilter>();
            if (mf == null)
            {
                mf = ringGo.AddComponent<MeshFilter>();
            }

            mf.sharedMesh = GetOrCreateRingMesh(_ringRadius, _ringWidth);

            MeshRenderer mr = ringGo.GetComponent<MeshRenderer>();
            if (mr == null)
            {
                mr = ringGo.AddComponent<MeshRenderer>();
            }

            mr.sharedMaterial = ringMaterial;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        public void SetSelected(bool isSelected)
        {
            if (_selectionRing != null && _selectionRing.activeSelf != isSelected)
            {
                _selectionRing.SetActive(isSelected);
            }
        }

        public static void BuildHollowRingGeometry(LineRenderer line, float radius, float width)
        {
            if (line == null)
            {
                return;
            }

            line.useWorldSpace = false;
            line.loop = true;
            line.positionCount = RingSegments;
            line.startWidth = width;
            line.endWidth = width;

            for (int i = 0; i < RingSegments; i++)
            {
                float angle = (i / (float)RingSegments) * Mathf.PI * 2f;
                float x = Mathf.Cos(angle) * radius;
                float z = Mathf.Sin(angle) * radius;
                line.SetPosition(i, new Vector3(x, 0f, z));
            }
        }

        private static Mesh GetOrCreateRingMesh(float radius, float width)
        {
            if (_sharedRingMesh != null
                && Mathf.Abs(_sharedMeshRadius - radius) < 0.001f
                && Mathf.Abs(_sharedMeshWidth - width) < 0.001f)
            {
                return _sharedRingMesh;
            }

            float halfW = Mathf.Max(0.01f, width * 0.5f);
            float innerR = Mathf.Max(0.05f, radius - halfW);
            float outerR = radius + halfW;

            int vertCount = RingSegments * 2;
            Vector3[] vertices = new Vector3[vertCount];
            Vector3[] normals = new Vector3[vertCount];
            int[] triangles = new int[RingSegments * 6];

            for (int i = 0; i < RingSegments; i++)
            {
                float angle = (i / (float)RingSegments) * Mathf.PI * 2f;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);

                int v0 = i * 2;
                vertices[v0] = new Vector3(cos * innerR, 0f, sin * innerR);
                vertices[v0 + 1] = new Vector3(cos * outerR, 0f, sin * outerR);
                normals[v0] = Vector3.up;
                normals[v0 + 1] = Vector3.up;

                int next = ((i + 1) % RingSegments) * 2;
                int t = i * 6;
                triangles[t] = v0;
                triangles[t + 1] = next;
                triangles[t + 2] = v0 + 1;
                triangles[t + 3] = v0 + 1;
                triangles[t + 4] = next;
                triangles[t + 5] = next + 1;
            }

            Mesh mesh = new Mesh
            {
                name = "SharedWolfSelectionRingMesh"
            };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);

            _sharedRingMesh = mesh;
            _sharedMeshRadius = radius;
            _sharedMeshWidth = width;
            return _sharedRingMesh;
        }
    }
}
