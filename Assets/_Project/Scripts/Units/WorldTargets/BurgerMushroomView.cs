using UnityEngine;

namespace WolfPack.Units.WorldTargets
{
    /// <summary>
    /// Low-poly Burger-Mushroom resource view (P0.2): sprouts smoothly from the snow like a mushroom
    /// and emits multi-layered burger crumb colors (bun, patty, lettuce, cheese) when eaten.
    /// Zero ECS references.
    /// </summary>
    public sealed class BurgerMushroomView : ResourcePointView
    {
        private const float GrowthDurationSeconds = 3.6f;
        private const float MinSproutScale = 0.14f;
        private const float CarriedMouthScale = 0.52f;

        private static readonly Color[] BurgerCrumbPalette =
        {
            new Color(0.88f, 0.64f, 0.24f, 1f), // Golden bun
            new Color(0.42f, 0.20f, 0.10f, 1f), // Juicy patty
            new Color(0.24f, 0.72f, 0.24f, 1f), // Crisp lettuce
            new Color(0.98f, 0.80f, 0.14f, 1f)  // Melted cheese
        };

        [SerializeField] private Transform _visualRoot;
        [SerializeField] private Collider _bodyCollider;

        private float _growthElapsed;
        private int _crumbColorCursor;

        public ResourceType Type => ResourceType.Burger;
        public bool IsFullyGrown => _growthElapsed >= GrowthDurationSeconds;
        public bool IsCarried { get; private set; }

        public Color NextBurgerCrumbColor()
        {
            Color c = BurgerCrumbPalette[_crumbColorCursor % BurgerCrumbPalette.Length];
            _crumbColorCursor++;
            return c;
        }

        public void TickGrowth(float deltaTime)
        {
            if (IsCarried || _growthElapsed >= GrowthDurationSeconds)
            {
                return;
            }

            _growthElapsed = Mathf.Min(GrowthDurationSeconds, _growthElapsed + deltaTime);
            ApplyGrowthScale();
        }

        public void SyncCarriedAtMouthSocket(Vector3 mouthWorldPos, Quaternion mouthRot)
        {
            // Keep burger upright-biased while following live Head/Chin_end bob & pickup/drop motion!
            Vector3 flatFwd = mouthRot * Vector3.forward;
            flatFwd.y *= 0.45f;
            Quaternion carryRot = flatFwd.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(flatFwd.normalized, Vector3.up)
                : mouthRot;
            Vector3 seatedPos = mouthWorldPos + Vector3.down * 0.14f;
            if (seatedPos.y < 0.02f) seatedPos.y = 0.02f;
            transform.SetPositionAndRotation(seatedPos, carryRot);

            if (!IsCarried)
            {
                IsCarried = true;
                Transform target = _visualRoot != null ? _visualRoot : transform;
                target.localScale = Vector3.one;
                if (_healthBarView != null) _healthBarView.gameObject.SetActive(false);
                if (_bodyCollider != null) _bodyCollider.enabled = false;
            }
        }

        public void SyncCarriedInWolfMouth(Vector3 wolfPos, Quaternion wolfRot)
        {
            // Hold full-size burger right in front of the tip of the wolf's snout!
            Vector3 mouthWorldPos = wolfPos + Vector3.up * 0.48f + (wolfRot * Vector3.forward) * 1.78f;
            transform.SetPositionAndRotation(mouthWorldPos, wolfRot);

            if (!IsCarried)
            {
                IsCarried = true;
                Transform target = _visualRoot != null ? _visualRoot : transform;
                target.localScale = Vector3.one;
                if (_healthBarView != null) _healthBarView.gameObject.SetActive(false);
                if (_bodyCollider != null) _bodyCollider.enabled = false;
            }
        }

        public void DropOnGround(Vector3 worldPos)
        {
            IsCarried = false;
            transform.SetPositionAndRotation(worldPos, Quaternion.identity);
            ApplyGrowthScale();
            if (_healthBarView != null) _healthBarView.gameObject.SetActive(true);
            if (_bodyCollider != null) _bodyCollider.enabled = true;
        }

        public override void OnSpawned()
        {
            base.OnSpawned();
            IsCarried = false;
            _growthElapsed = 0f;
            if (_healthBarView != null) _healthBarView.gameObject.SetActive(true);
            if (_bodyCollider != null) _bodyCollider.enabled = true;
            ApplyGrowthScale();
        }

        public override void OnDespawned()
        {
            base.OnDespawned();
            IsCarried = false;
        }

        private void ApplyGrowthScale()
        {
            Transform target = _visualRoot != null ? _visualRoot : transform;
            float t = Mathf.Clamp01(_growthElapsed / GrowthDurationSeconds);
            // Smooth mushroom pop-up curve
            float smooth = t * t * (3f - 2f * t);
            float s = Mathf.Lerp(MinSproutScale, 1f, smooth);
            target.localScale = new Vector3(s, s, s);
        }
    }
}
