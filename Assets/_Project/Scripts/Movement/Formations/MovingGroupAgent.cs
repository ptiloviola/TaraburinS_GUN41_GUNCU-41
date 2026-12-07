using System;
using UnityEngine;

namespace WolfPack.Movement
{
    [RequireComponent(typeof(MoveAgent))]
    public sealed class MovingGroupAgent : MonoBehaviour
    {
        [SerializeField] private MoveAgent _moveAgent;

        public event Action<MovingGroupAgent> OnGroupMovementCompleted;

        public MoveAgent MoveAgent => _moveAgent;
        public bool IsInGroup { get; private set; }
        public bool IsCompleted { get; private set; }

        private void Awake()
        {
            if (_moveAgent == null)
            {
                _moveAgent = GetComponent<MoveAgent>();
            }

            if (_moveAgent == null)
            {
                throw new InvalidOperationException($"{nameof(MovingGroupAgent)} on '{name}' requires a {nameof(MoveAgent)}.");
            }
        }

        public void BeginGroupMovement()
        {
            IsInGroup = true;
            IsCompleted = false;
        }

        public void CompleteGroupMovement()
        {
            if (IsCompleted)
            {
                return;
            }

            IsCompleted = true;
            IsInGroup = false;
            _moveAgent.Stop();
            OnGroupMovementCompleted?.Invoke(this);
        }

        public void ResetGroupState()
        {
            IsInGroup = false;
            IsCompleted = false;
        }
    }
}
