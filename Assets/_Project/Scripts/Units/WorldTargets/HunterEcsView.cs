using UnityEngine;
using UnityEngine.AI;

namespace WolfPack.Units.WorldTargets
{
    /// <summary>
    /// Humble View for the animated ranged Cowboy Hunter enemy in WolfPackEcsScene.
    /// Inherits AttackTargetView so existing raycast targeting, health bar and ComponentPool work seamlessly
    /// while keeping 0 references to EcsProto in WolfPack.Runtime!
    /// </summary>
    public sealed class HunterEcsView : AttackTargetView
    {
        public static readonly int AnimIdleGun = Animator.StringToHash("Idle_Gun");
        public static readonly int AnimRunFront = Animator.StringToHash("Run_Front");
        public static readonly int AnimRunBack = Animator.StringToHash("Run_Back");
        public static readonly int AnimRunShooter = Animator.StringToHash("Run_Shooter");
        public static readonly int AnimRunDamage = Animator.StringToHash("Run_Damage");
        public static readonly int AnimDeath = Animator.StringToHash("Death");

        private const float MuzzleFlashDurationSeconds = 0.085f;
        private const float TracerDurationSeconds = 0.11f;

        [SerializeField] private Animator _animator;
        [SerializeField] private Transform _muzzlePoint;
        [SerializeField] private GameObject _muzzleFlashObject;
        [SerializeField] private LineRenderer _tracerLine;
        [SerializeField] private Collider _bodyCollider;
        [SerializeField] private NavMeshAgent _navMeshAgent;

        private Transform _cachedTransform;
        private int _lastAnimHash;
        private uint _lastAnimRevision;
        private float _muzzleTimer;
        private float _tracerTimer;
        private float _navRepathTimer;
        private Vector3 _lastNavDest;

        public Vector3 MuzzleWorldPosition
        {
            get
            {
                Transform tr = _cachedTransform != null ? _cachedTransform : transform;
                if (_muzzlePoint != null && (_muzzlePoint.position.y - tr.position.y) > 0.75f)
                {
                    return _muzzlePoint.position;
                }

                // Exact cowboy rifle barrel tip height (1.38 m) & forward reach (0.95 m)
                return tr.position + Vector3.up * 1.38f + tr.forward * 0.95f + tr.right * 0.14f;
            }
        }

        protected override void Awake()
        {
            base.Awake();
            _cachedTransform = transform;
            HideShotVfxImmediate();
        }

        public void SyncTransform(Vector3 worldPos, Quaternion worldRot)
        {
            if (_cachedTransform == null)
            {
                _cachedTransform = transform;
            }

            _cachedTransform.SetPositionAndRotation(worldPos, worldRot);
        }

        public void SyncRotationOnly(Quaternion worldRot)
        {
            if (_cachedTransform == null)
            {
                _cachedTransform = transform;
            }

            _cachedTransform.rotation = worldRot;
        }

        public bool HasActiveNavAgent => _navMeshAgent != null && _navMeshAgent.enabled && _navMeshAgent.isOnNavMesh;

        public void CommandNavMove(Vector3 worldDestination, float speed, float deltaTime)
        {
            if (!HasActiveNavAgent)
            {
                return;
            }

            _navMeshAgent.speed = speed;
            _navMeshAgent.isStopped = false;
            _navRepathTimer -= deltaTime;

            Vector3 diff = worldDestination - _lastNavDest;
            diff.y = 0f;
            if (_navRepathTimer <= 0f || diff.sqrMagnitude > 1.0f || !_navMeshAgent.hasPath)
            {
                _navRepathTimer = 0.22f;
                _lastNavDest = worldDestination;
                _navMeshAgent.SetDestination(worldDestination);
            }
        }

        public void StopNav()
        {
            if (!HasActiveNavAgent)
            {
                return;
            }

            if (!_navMeshAgent.isStopped)
            {
                _navMeshAgent.isStopped = true;
                _navMeshAgent.ResetPath();
            }

            _navMeshAgent.velocity = Vector3.zero;
        }

        public void ApplyNavRecoilOffset(Vector3 delta)
        {
            if (HasActiveNavAgent)
            {
                _navMeshAgent.Move(delta);
            }
        }

        public Vector3 GetNavVelocity()
        {
            return HasActiveNavAgent ? _navMeshAgent.velocity : Vector3.zero;
        }

        public void WarpNav(Vector3 worldPos)
        {
            if (_navMeshAgent != null)
            {
                if (!_navMeshAgent.enabled)
                {
                    _navMeshAgent.enabled = true;
                }

                _navMeshAgent.Warp(worldPos);
                _navMeshAgent.isStopped = true;
                _navMeshAgent.updateRotation = false;
            }
        }

        public void SyncAnimation(int stateHash, float crossFadeDuration, bool forceRestart, uint revision, float animSpeed = 1f)
        {
            if (_animator == null || stateHash == 0)
            {
                return;
            }

            _animator.speed = Mathf.Clamp(animSpeed, 0.35f, 2.2f);

            if (stateHash == _lastAnimHash && revision == _lastAnimRevision)
            {
                return;
            }

            _lastAnimHash = stateHash;
            _lastAnimRevision = revision;

            if (forceRestart)
            {
                _animator.CrossFadeInFixedTime(stateHash, crossFadeDuration, 0, 0f);
            }
            else
            {
                _animator.CrossFadeInFixedTime(stateHash, crossFadeDuration, 0);
            }
        }

        public void TriggerShotVfx(Vector3 impactWorldPos)
        {
            Vector3 muzzlePos = MuzzleWorldPosition;

            if (_muzzleFlashObject != null)
            {
                _muzzleFlashObject.transform.position = muzzlePos;
                Vector3 aimDir = impactWorldPos - muzzlePos;
                if (aimDir.sqrMagnitude > 0.001f)
                {
                    _muzzleFlashObject.transform.rotation = Quaternion.LookRotation(aimDir.normalized, Vector3.up)
                        * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
                }

                _muzzleFlashObject.SetActive(true);
                _muzzleTimer = MuzzleFlashDurationSeconds;
            }

            if (_tracerLine != null)
            {
                _tracerLine.positionCount = 2;
                _tracerLine.SetPosition(0, muzzlePos);
                _tracerLine.SetPosition(1, impactWorldPos);
                _tracerLine.enabled = true;
                _tracerTimer = TracerDurationSeconds;
            }
        }

        public void TickVfx(float deltaTime)
        {
            if (_muzzleTimer > 0f)
            {
                _muzzleTimer -= deltaTime;
                if (_muzzleTimer <= 0f && _muzzleFlashObject != null)
                {
                    _muzzleFlashObject.SetActive(false);
                }
            }

            if (_tracerTimer > 0f)
            {
                _tracerTimer -= deltaTime;
                if (_tracerTimer <= 0f && _tracerLine != null)
                {
                    _tracerLine.enabled = false;
                }
            }
        }

        public void SetDyingState()
        {
            HideShotVfxImmediate();
            if (_navMeshAgent != null)
            {
                if (_navMeshAgent.enabled && _navMeshAgent.isOnNavMesh)
                {
                    _navMeshAgent.isStopped = true;
                    _navMeshAgent.ResetPath();
                }

                _navMeshAgent.enabled = false;
            }

            if (_healthBarView != null)
            {
                _healthBarView.gameObject.SetActive(false);
            }

            if (_bodyCollider != null)
            {
                _bodyCollider.enabled = false;
            }

            if (_animator != null)
            {
                _animator.speed = 1f;
                _lastAnimHash = AnimDeath;
                _animator.CrossFadeInFixedTime(AnimDeath, 0.12f, 0, 0f);
            }
        }

        public void FreezeAsCorpse()
        {
            HideShotVfxImmediate();
            if (_navMeshAgent != null)
            {
                _navMeshAgent.enabled = false;
            }

            if (_healthBarView != null)
            {
                _healthBarView.gameObject.SetActive(false);
            }

            if (_bodyCollider != null)
            {
                // Keep collider enabled so players can RMB-click dead hunters to eat them via context menu!
                _bodyCollider.enabled = true;
            }

            if (_animator != null)
            {
                _animator.enabled = false;
            }
        }

        public override void OnSpawned()
        {
            base.OnSpawned();
            _lastAnimHash = 0;
            _lastAnimRevision = 0;
            _navRepathTimer = 0f;
            HideShotVfxImmediate();
            if (_healthBarView != null)
            {
                _healthBarView.gameObject.SetActive(true);
            }

            if (_bodyCollider != null)
            {
                _bodyCollider.enabled = true;
            }

            if (_navMeshAgent != null)
            {
                _navMeshAgent.enabled = true;
                _navMeshAgent.updateRotation = false;
                if (_navMeshAgent.isOnNavMesh)
                {
                    _navMeshAgent.isStopped = false;
                }
            }

            if (_animator != null)
            {
                _animator.enabled = true;
                _animator.Rebind();
                _animator.Play(AnimIdleGun, 0, 0f);
                _lastAnimHash = AnimIdleGun;
            }
        }

        public override void OnDespawned()
        {
            base.OnDespawned();
            HideShotVfxImmediate();
            if (_navMeshAgent != null)
            {
                _navMeshAgent.enabled = false;
            }

            _lastAnimHash = 0;
            _lastAnimRevision = 0;
        }

        private void HideShotVfxImmediate()
        {
            _muzzleTimer = 0f;
            _tracerTimer = 0f;
            if (_muzzleFlashObject != null)
            {
                _muzzleFlashObject.SetActive(false);
            }

            if (_tracerLine != null)
            {
                _tracerLine.enabled = false;
            }
        }
    }
}
