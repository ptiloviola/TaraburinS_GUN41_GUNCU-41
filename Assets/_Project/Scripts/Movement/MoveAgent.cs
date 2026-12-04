using System;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure;

namespace WolfPack.Movement
{
    [RequireComponent(typeof(NavMeshAgent))]
    public sealed class MoveAgent : MonoBehaviour
    {
        [SerializeField] private NavMeshAgent _navMeshAgent;

        private Vector3 _finalDestination;
        private Vector3 _intermediateWaypoint;
        private bool _hasIntermediateWaypoint;
        private bool _hasActiveDestination;
        private float _cornerReachDistance = 1.5f;

        public Vector3 Position => transform.position;
        public Vector3 FinalDestination => _finalDestination;
        public float Radius => _navMeshAgent != null ? _navMeshAgent.radius : 0.5f;
        public float CurrentSpeed => _navMeshAgent != null && _navMeshAgent.enabled ? _navMeshAgent.velocity.magnitude : 0f;
        public bool HasActiveDestination => _hasActiveDestination;

        private void Awake()
        {
            if (_navMeshAgent == null)
            {
                _navMeshAgent = GetComponent<NavMeshAgent>();
            }

            if (_navMeshAgent == null)
            {
                throw new InvalidOperationException($"{nameof(MoveAgent)} on '{name}' requires a {nameof(NavMeshAgent)}.");
            }
        }

        public void SetSpeed(float speed)
        {
            if (speed <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(speed), "MoveAgent speed must be positive.");
            }

            _navMeshAgent.speed = speed;
        }

        public void SetDestination(Vector3 destination, float stoppingDistance = 0.25f)
        {
            if (!_navMeshAgent.isOnNavMesh)
            {
                return;
            }

            _finalDestination = destination;
            _hasIntermediateWaypoint = false;
            _hasActiveDestination = true;
            _navMeshAgent.stoppingDistance = stoppingDistance;
            _navMeshAgent.isStopped = false;
            _navMeshAgent.SetDestination(destination);
        }

        public void SetDestinationWithCornerWaypoint(
            Vector3 intermediateWaypoint,
            Vector3 finalDestination,
            float cornerReachDistance,
            float stoppingDistance = 0.25f)
        {
            if (!_navMeshAgent.isOnNavMesh)
            {
                return;
            }

            _finalDestination = finalDestination;
            _intermediateWaypoint = intermediateWaypoint;
            _cornerReachDistance = Mathf.Max(0.5f, cornerReachDistance);
            _hasIntermediateWaypoint = true;
            _hasActiveDestination = true;

            _navMeshAgent.stoppingDistance = stoppingDistance;
            _navMeshAgent.isStopped = false;
            _navMeshAgent.SetDestination(intermediateWaypoint);
        }

        public void TickWaypoints()
        {
            if (!_hasActiveDestination || !_hasIntermediateWaypoint || !_navMeshAgent.isOnNavMesh)
            {
                return;
            }

            Vector3 delta = _intermediateWaypoint - transform.position;
            delta.y = 0f;

            if (delta.sqrMagnitude <= _cornerReachDistance * _cornerReachDistance)
            {
                _hasIntermediateWaypoint = false;
                _navMeshAgent.SetDestination(_finalDestination);
            }
        }

        public bool HasReachedDestination(float arrivalThreshold)
        {
            if (!_hasActiveDestination)
            {
                return true;
            }

            if (_hasIntermediateWaypoint)
            {
                return false;
            }

            if (!_navMeshAgent.isOnNavMesh || _navMeshAgent.pathPending)
            {
                return false;
            }

            float effectiveThreshold = Mathf.Max(arrivalThreshold, _navMeshAgent.stoppingDistance);
            return _navMeshAgent.remainingDistance <= effectiveThreshold;
        }

        public void SetUpdateRotation(bool enabled)
        {
            if (_navMeshAgent != null)
            {
                _navMeshAgent.updateRotation = enabled;
            }
        }

        public void SetAvoidancePriority(int priority)
        {
            if (_navMeshAgent != null)
            {
                _navMeshAgent.avoidancePriority = Mathf.Clamp(priority, 0, 99);
            }
        }

        public void ApplySeparationOffset(Vector3 worldOffset)
        {
            if (_navMeshAgent != null && _navMeshAgent.enabled && _navMeshAgent.isOnNavMesh)
            {
                worldOffset.y = 0f;
                _navMeshAgent.Move(worldOffset);
            }
        }

        public void Stop()
        {
            _hasActiveDestination = false;
            _hasIntermediateWaypoint = false;

            if (_navMeshAgent != null && _navMeshAgent.enabled && _navMeshAgent.isOnNavMesh)
            {
                _navMeshAgent.isStopped = true;
                _navMeshAgent.ResetPath();
                _navMeshAgent.velocity = Vector3.zero;
            }
        }

        public void WarpTo(Vector3 worldPosition)
        {
            _hasActiveDestination = false;
            _hasIntermediateWaypoint = false;

            if (NavMesh.SamplePosition(worldPosition, out NavMeshHit hit, GameConstants.Physics.NavMeshSampleDistance, NavMesh.AllAreas))
            {
                _navMeshAgent.Warp(hit.position);
            }
            else
            {
                _navMeshAgent.Warp(worldPosition);
            }

            _navMeshAgent.isStopped = true;
            _navMeshAgent.ResetPath();
        }
    }
}
