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
        private Renderer _bodyRenderer;
        private int _lastAnimHash;
        private uint _lastAnimRevision;
        private bool _isCarriedPoseActive;

        public ResourceType Type => _sheepType;
        public bool IsDead { get; private set; }

        /// <summary>
        /// Exact world-space center of the sheep's rendered mesh (matches lying flank torso center 1:1 for blood smearing).
        /// </summary>
        public Vector3 VisualBodyWorldCenter
        {
            get
            {
                if (_bodyRenderer == null)
                {
                    _bodyRenderer = GetComponentInChildren<Renderer>();
                }

                if (_bodyRenderer != null)
                {
                    return _bodyRenderer.bounds.center;
                }

                return _cachedTransform != null ? _cachedTransform.position : transform.position;
            }
        }

        protected override void Awake()
        {
            base.Awake();
            _cachedTransform = transform;
            _bodyRenderer = GetComponentInChildren<Renderer>();
        }

        public void SyncTransform(Vector3 worldPos, Quaternion worldRot)
        {
            if (_cachedTransform == null) _cachedTransform = transform;
            if (_isCarriedPoseActive)
            {
                _isCarriedPoseActive = false;
                if (_visualRoot != null)
                {
                    _visualRoot.localPosition = Vector3.zero;
                    _visualRoot.localRotation = Quaternion.identity;
                }
            }

            _cachedTransform.SetPositionAndRotation(worldPos, worldRot);
        }

        /// <summary>
        /// Phase 3 HeavyDrag presentation: lays the sheep cleanly on its flank on the snow
        /// and slides it along the ground behind the dragging wolf's jaws (replaces old upside-down back carry!).
        /// </summary>
        public void SyncDraggedOnGround(Vector3 groundWorldPos, float dragYawDeg)
        {
            if (_cachedTransform == null) _cachedTransform = transform;
            _cachedTransform.SetPositionAndRotation(groundWorldPos, Quaternion.Euler(0f, dragYawDeg, 0f));

            if (!_isCarriedPoseActive)
            {
                _isCarriedPoseActive = true;
                if (_visualRoot != null)
                {
                    // +90 deg Z roll rotates the upright scaled torso (+Y ~0.75m) to -X; offset +0.74m X re-centers
                    // the sheep's lying body squarely on transform.position so jaws & blood smears align dead-center!
                    _visualRoot.localPosition = new Vector3(0.74f, 0.34f, 0f);
                    _visualRoot.localRotation = Quaternion.Euler(0f, 0f, 90f);
                }

                if (_healthBarView != null) _healthBarView.gameObject.SetActive(false);
                if (_bodyCollider != null) _bodyCollider.enabled = false;
                if (_animator != null && _animator.enabled)
                {
                    _animator.speed = 0.25f;
                    _lastAnimHash = AnimIdle;
                    _animator.CrossFadeInFixedTime(AnimIdle, 0.12f, 0);
                }
            }
        }

        public void SyncCarriedOnWolfBack(Vector3 wolfPos, Quaternion wolfRot)
        {
            if (_cachedTransform == null) _cachedTransform = transform;
            Vector3 backWorldPos = wolfPos + Vector3.up * 1.88f + (wolfRot * Vector3.back) * 0.06f;
            _cachedTransform.SetPositionAndRotation(backWorldPos, wolfRot);

            if (!_isCarriedPoseActive)
            {
                _isCarriedPoseActive = true;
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
            _isCarriedPoseActive = false;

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
            _isCarriedPoseActive = false;
            if (_visualRoot != null)
            {
                _visualRoot.localPosition = Vector3.zero;
                _visualRoot.localRotation = Quaternion.identity;
            }
        }
    }
}
