using UnityEngine;
using UnityEngine.AI;

namespace WolfPack.Movement
{
    [RequireComponent(typeof(NavMeshObstacle))]
    public sealed class MovingObstacle : MonoBehaviour
    {
        [SerializeField] private Vector3 _moveAxis = Vector3.right;
        [SerializeField] private float _amplitude = 4f;
        [SerializeField] private float _speed = 1.2f;

        private Vector3 _origin;
        private float _phase;

        private void Awake()
        {
            _origin = transform.position;
        }

        private void Update()
        {
            _phase += Time.deltaTime * _speed;
            float offset = Mathf.Sin(_phase) * _amplitude;
            transform.position = _origin + _moveAxis.normalized * offset;
        }
    }
}
