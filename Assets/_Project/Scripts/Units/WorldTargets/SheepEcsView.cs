using UnityEngine;

namespace WolfPack.Units.WorldTargets
{
    /// <summary>
    /// Humble View for wandering White &amp; Grey Sheep resources (P0.2, 0 ECS refs).
    /// Supports Idle/Walk/Eat/Death animations and flipping upside-down onto a wolf's back while being carried to the Lair!
    /// </summary>
    public sealed class SheepEcsView : ResourcePointView
    {
        public static readonly int AnimIdle = Animator.StringToHash("Idle");
        public static readonly int AnimWalk = Animator.StringToHash("Walk");
        public static readonly int AnimEat = Animator.StringToHash("Eat");
        public static readonly int AnimDeath = Animator.StringToHash("Death");

        [SerializeField] private ResourceType _sheepType = ResourceType.WhiteSheep;
        [SerializeField] private Animator _animator;
        [SerializeField] private Transform _visualRoot;
        [SerializeField] private Collider _bodyCollider;

        private Transform _cachedTransform;
        private int _lastAnimHash;
        private uint _lastAnimRevision;
        private bool _isCarriedUpsideDown;

        public ResourceType Type => _sheepType;
        public bool IsDead { get; private set; }

        protected override void Awake()
        {
            base.Awake();
            _cachedTransform = transform;
        }

        public void SyncTransform(Vector3 worldPos, Quaternion worldRot)
        {
            if (_cachedTransform == null) _cachedTransform = transform;
            if (_isCarriedUpsideDown)
            {
                _isCarriedUpsideDown = false;
                if (_visualRoot != null)
                {
                    _visualRoot.localPosition = Vector3.zero;
                    _visualRoot.localRotation = Quaternion.identity;
                }
            }

            _cachedTransform.SetPositionAndRotation(worldPos, worldRot);
        }

        public void SyncCarriedOnWolfBack(Vector3 wolfPos, Quaternion wolfRot)
        {
            if (_cachedTransform == null) _cachedTransform = transform;
            // Rest the sheep upside-down cleanly ON TOP of the wolf's back (pivot is at hooves, so +1.88m places body onto spine!)
            Vector3 backWorldPos = wolfPos + Vector3.up * 1.88f + (wolfRot * Vector3.back) * 0.06f;
            _cachedTransform.SetPositionAndRotation(backWorldPos, wolfRot);

            if (!_isCarriedUpsideDown)
            {
                _isCarriedUpsideDown = true;
                if (_visualRoot != null)
                {
                    _visualRoot.localPosition = Vector3.zero;
                    _visualRoot.localRotation = Quaternion.Euler(0f, 0f, 180f);
                }

                if (_healthBarView != null) _healthBarView.gameObject.SetActive(false);
                if (_bodyCollider != null) _bodyCollider.enabled = false;
            }
        }

        public void SyncAnimation(int stateHash, float crossFade, uint revision, float animSpeed = 1f)
        {
            if (_animator == null || !_animator.enabled || stateHash == 0)
            {
                return;
            }

            _animator.speed = Mathf.Clamp(animSpeed, 0.4f, 2.0f);
            if (stateHash == _lastAnimHash && revision == _lastAnimRevision)
            {
                return;
            }

            _lastAnimHash = stateHash;
            _lastAnimRevision = revision;
            _animator.CrossFadeInFixedTime(stateHash, crossFade, 0);
        }

        public void SetDeadVisuals()
        {
            IsDead = true;
            if (_healthBarView != null) _healthBarView.gameObject.SetActive(false);
            if (_bodyCollider != null)
            {
                _bodyCollider.enabled = true; // Keep clickable for RMB "Eat Corpse"!
                if (_bodyCollider is CapsuleCollider cap)
                {
                    cap.radius = 0.95f;
                }
            }
            if (_animator != null && _animator.enabled)
            {
                _animator.speed = 1f;
                _lastAnimHash = AnimDeath;
                _animator.CrossFadeInFixedTime(AnimDeath, 0.12f, 0, 0f);
            }
        }

        public override void OnSpawned()
        {
            base.OnSpawned();
            IsDead = false;
            _lastAnimHash = 0;
            _lastAnimRevision = 0;
            _isCarriedUpsideDown = false;

            if (_visualRoot != null)
            {
                _visualRoot.localPosition = Vector3.zero;
                _visualRoot.localRotation = Quaternion.identity;
            }

            if (_healthBarView != null) _healthBarView.gameObject.SetActive(true);
            if (_bodyCollider != null)
            {
                _bodyCollider.enabled = true;
                if (_bodyCollider is CapsuleCollider cap)
                {
                    cap.radius = 0.62f;
                }
            }

            if (_animator != null)
            {
                _animator.enabled = true;
                _animator.Rebind();
                _animator.Play(AnimIdle, 0, 0f);
                _lastAnimHash = AnimIdle;
            }
        }

        public override void OnDespawned()
        {
            base.OnDespawned();
            IsDead = false;
            _isCarriedUpsideDown = false;
            if (_visualRoot != null)
            {
                _visualRoot.localPosition = Vector3.zero;
                _visualRoot.localRotation = Quaternion.identity;
            }
        }
    }
}
