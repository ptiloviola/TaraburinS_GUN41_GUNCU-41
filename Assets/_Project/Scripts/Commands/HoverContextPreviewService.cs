using System;
using UnityEngine;
using WolfPack.Input;
using WolfPack.Movement;
using WolfPack.UI;
using WolfPack.Units;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.Commands
{
    public sealed class HoverContextPreviewService : ITickable
    {
        private enum HoverCacheKind
        {
            Hidden = 0,
            DragFormation = 1,
            AttackTarget = 2,
            ResourcePoint = 3,
            Wolf = 4,
            GroundMove = 5,
            GroundAttackMove = 6
        }

        private const float HoverTargetSphereCastRadius = 0.45f;
        private const int HoverHitBufferCapacity = 16;

        private static readonly Color AttackColor = new Color(1f, 0.35f, 0.35f, 1f);
        private static readonly Color AttackMoveColor = new Color(1f, 0.55f, 0.25f, 1f);
        private static readonly Color EatColor = new Color(1f, 0.85f, 0.3f, 1f);
        private static readonly Color MoveColor = new Color(0.55f, 0.92f, 1f, 1f);
        private static readonly Color SelectColor = new Color(0.45f, 1f, 0.55f, 1f);
        private static readonly Color AlphaSelectColor = new Color(1f, 0.84f, 0.25f, 1f);

        private readonly IInputService _inputService;
        private readonly InputSettings _inputSettings;
        private readonly SelectionService _selectionService;
        private readonly ObjectsMover _objectsMover;
        private readonly UnitCommandService _commandService;
        private readonly Camera _camera;
        private readonly RaycastHit[] _hoverHitsBuffer = new RaycastHit[HoverHitBufferCapacity];

        private HoverCacheKind _cachedHoverKind;
        private int _cachedHoverTargetId;
        private int _cachedHoverStatA;
        private int _cachedHoverStatB;
        private int _cachedHoverStatC;
        private int _cachedHoverStatD;
        private int _cachedHoverFlags;
        private string _cachedHoverDynamicTag;
        private string _cachedHoverLabel = string.Empty;
        private Color _cachedHoverColor;

        public event Action<ContextCommandPreview> OnHoverContextChanged;

        public HoverContextPreviewService(
            IInputService inputService,
            InputSettings inputSettings,
            SelectionService selectionService,
            ObjectsMover objectsMover,
            UnitCommandService commandService,
            Camera camera)
        {
            _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
            _inputSettings = inputSettings != null ? inputSettings : throw new ArgumentNullException(nameof(inputSettings));
            _selectionService = selectionService ?? throw new ArgumentNullException(nameof(selectionService));
            _objectsMover = objectsMover ?? throw new ArgumentNullException(nameof(objectsMover));
            _commandService = commandService ?? throw new ArgumentNullException(nameof(commandService));
            _camera = camera != null ? camera : throw new ArgumentNullException(nameof(camera));
        }

        public void Tick()
        {
            if (_inputService.IsPointerOverUi)
            {
                HideHoverIfNeeded();
                return;
            }

            Vector2 pointerPos = _inputService.PointerScreenPosition;
            if (_commandService.IsFormationDragActive)
            {
                EmitFormationDragPreview(pointerPos);
                return;
            }

            Ray ray = _camera.ScreenPointToRay(pointerPos);
            float maxDist = _inputSettings.Balance.RaycastMaxDistance;
            DetectHoveredEntities(ray, maxDist, out AttackTargetView attackTarget, out ResourcePointView resourcePoint, out WolfUnitFacade hoveredWolf);

            bool hasSelection = _selectionService.SelectedCount > 0;
            bool isQueueing = _inputService.IsAdditiveModifierHeld;
            int baseFlags = (hasSelection ? 1 : 0) | (isQueueing ? 2 : 0);

            if (attackTarget != null)
            {
                EmitAttackTargetPreview(attackTarget, hasSelection, isQueueing, baseFlags, pointerPos);
                return;
            }

            if (resourcePoint != null)
            {
                EmitResourcePointPreview(resourcePoint, hasSelection, isQueueing, baseFlags, pointerPos);
                return;
            }

            if (hoveredWolf != null)
            {
                EmitWolfPreview(hoveredWolf, pointerPos);
                return;
            }

            if (hasSelection && Physics.Raycast(ray, maxDist))
            {
                EmitGroundMovePreview(isQueueing, baseFlags, pointerPos);
                return;
            }

            HideHoverIfNeeded();
        }

        private void HideHoverIfNeeded()
        {
            if (_cachedHoverKind != HoverCacheKind.Hidden)
            {
                _cachedHoverKind = HoverCacheKind.Hidden;
                OnHoverContextChanged?.Invoke(ContextCommandPreview.Hidden);
            }
        }

        private void EmitFormationDragPreview(Vector2 pointerPos)
        {
            string stratName = _objectsMover.ActiveStrategy.DisplayName;
            if (_cachedHoverKind != HoverCacheKind.DragFormation || _cachedHoverDynamicTag != stratName)
            {
                _cachedHoverKind = HoverCacheKind.DragFormation;
                _cachedHoverDynamicTag = stratName;
                _cachedHoverLabel = $"Ориентация строя: {stratName}";
                _cachedHoverColor = MoveColor;
            }

            OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, _cachedHoverLabel, _cachedHoverColor, pointerPos));
        }

        private void DetectHoveredEntities(
            Ray ray,
            float maxDist,
            out AttackTargetView attackTarget,
            out ResourcePointView resourcePoint,
            out WolfUnitFacade hoveredWolf)
        {
            attackTarget = null;
            resourcePoint = null;
            hoveredWolf = null;

            int hitCount = Physics.SphereCastNonAlloc(ray, HoverTargetSphereCastRadius, _hoverHitsBuffer, maxDist);
            for (int i = 0; i < hitCount; i++)
            {
                Collider col = _hoverHitsBuffer[i].collider;
                if (col == null) continue;

                if (attackTarget == null)
                {
                    AttackTargetView candidate = col.GetComponentInParent<AttackTargetView>();
                    if (candidate != null && !candidate.IsDepleted) attackTarget = candidate;
                }

                if (resourcePoint == null)
                {
                    ResourcePointView candidate = col.GetComponentInParent<ResourcePointView>();
                    if (candidate != null && !candidate.IsDepleted) resourcePoint = candidate;
                }

                if (hoveredWolf == null)
                {
                    WolfUnitFacade candidate = col.GetComponentInParent<WolfUnitFacade>();
                    if (candidate != null) hoveredWolf = candidate;
                }
            }
        }

        private void EmitAttackTargetPreview(
            AttackTargetView target,
            bool hasSelection,
            bool isQueueing,
            int baseFlags,
            Vector2 pointerPos)
        {
            int targetId = target.GetInstanceID();
            int hp = Mathf.CeilToInt(target.CurrentHealth);
            int maxHp = Mathf.CeilToInt(target.MaxHealth);
            if (_cachedHoverKind != HoverCacheKind.AttackTarget
                || _cachedHoverTargetId != targetId
                || _cachedHoverStatA != hp
                || _cachedHoverStatB != maxHp
                || _cachedHoverFlags != baseFlags)
            {
                _cachedHoverKind = HoverCacheKind.AttackTarget;
                _cachedHoverTargetId = targetId;
                _cachedHoverStatA = hp;
                _cachedHoverStatB = maxHp;
                _cachedHoverFlags = baseFlags;
                string queueSuffix = isQueueing ? " [В очередь]" : string.Empty;
                _cachedHoverLabel = hasSelection
                    ? $"Атака (ПКМ){queueSuffix}  [{hp}/{maxHp} HP]"
                    : $"Цель атаки  [{hp}/{maxHp} HP]";
                _cachedHoverColor = AttackColor;
            }

            OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, _cachedHoverLabel, _cachedHoverColor, pointerPos));
        }

        private void EmitResourcePointPreview(
            ResourcePointView resource,
            bool hasSelection,
            bool isQueueing,
            int baseFlags,
            Vector2 pointerPos)
        {
            int targetId = resource.GetInstanceID();
            int hp = Mathf.CeilToInt(resource.CurrentHealth);
            int maxHp = Mathf.CeilToInt(resource.MaxHealth);
            if (_cachedHoverKind != HoverCacheKind.ResourcePoint
                || _cachedHoverTargetId != targetId
                || _cachedHoverStatA != hp
                || _cachedHoverStatB != maxHp
                || _cachedHoverFlags != baseFlags)
            {
                _cachedHoverKind = HoverCacheKind.ResourcePoint;
                _cachedHoverTargetId = targetId;
                _cachedHoverStatA = hp;
                _cachedHoverStatB = maxHp;
                _cachedHoverFlags = baseFlags;
                string queueSuffix = isQueueing ? " [В очередь]" : string.Empty;
                _cachedHoverLabel = hasSelection
                    ? $"Поедание (ПКМ){queueSuffix}  [{hp}/{maxHp}]"
                    : $"Еда / Ресурс  [{hp}/{maxHp}]";
                _cachedHoverColor = EatColor;
            }

            OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, _cachedHoverLabel, _cachedHoverColor, pointerPos));
        }

        private void EmitWolfPreview(WolfUnitFacade wolf, Vector2 pointerPos)
        {
            int targetId = wolf.GetInstanceID();
            int hp = Mathf.CeilToInt(wolf.CurrentHealth);
            int rank = Mathf.RoundToInt(wolf.Dominance);
            int satiety = Mathf.RoundToInt(wolf.Satiety);
            int powerTenths = Mathf.RoundToInt(wolf.CombatPowerMultiplier * 10f);
            int wolfFlags = (wolf.IsDesperatelyHungry ? 1 : 0) | (wolf.IsAlpha ? 2 : 0) | ((int)wolf.RankTier << 2) | ((int)wolf.CurrentActivityStatus << 5);
            string statusLabel = WolfUiTextFormatter.FormatActivityStatus(wolf.CurrentActivityStatus);

            if (_cachedHoverKind != HoverCacheKind.Wolf
                || _cachedHoverTargetId != targetId
                || _cachedHoverStatA != hp
                || _cachedHoverStatB != rank
                || _cachedHoverStatC != satiety
                || _cachedHoverStatD != powerTenths
                || _cachedHoverFlags != wolfFlags)
            {
                _cachedHoverKind = HoverCacheKind.Wolf;
                _cachedHoverTargetId = targetId;
                _cachedHoverStatA = hp;
                _cachedHoverStatB = rank;
                _cachedHoverStatC = satiety;
                _cachedHoverStatD = powerTenths;
                _cachedHoverFlags = wolfFlags;

                string rankTitle = WolfUiTextFormatter.FormatRankTitle(wolf.RankTier);
                string power = (powerTenths * 0.1f).ToString("0.0");
                string hungerTag = wolf.IsDesperatelyHungry ? " [ЗЛОЙ/ГОЛОД!]" : string.Empty;
                _cachedHoverLabel = $"{rankTitle} [HP {hp} | Ранг {rank} | Сытость {satiety}% | Сила x{power}{hungerTag}] • {statusLabel}";
                _cachedHoverColor = wolf.IsDesperatelyHungry
                    ? AttackColor
                    : (wolf.IsAlpha ? AlphaSelectColor : SelectColor);
            }

            OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, _cachedHoverLabel, _cachedHoverColor, pointerPos));
        }

        private void EmitGroundMovePreview(bool isQueueing, int baseFlags, Vector2 pointerPos)
        {
            HoverCacheKind groundKind = _commandService.IsAttackMoveArmed
                ? HoverCacheKind.GroundAttackMove
                : HoverCacheKind.GroundMove;

            if (_cachedHoverKind != groundKind || _cachedHoverFlags != baseFlags)
            {
                _cachedHoverKind = groundKind;
                _cachedHoverFlags = baseFlags;
                string queueSuffix = isQueueing ? " [В очередь]" : string.Empty;
                if (_commandService.IsAttackMoveArmed)
                {
                    _cachedHoverLabel = $"Атака-движение (ПКМ){queueSuffix}";
                    _cachedHoverColor = AttackMoveColor;
                }
                else
                {
                    _cachedHoverLabel = $"Перемещение (ПКМ / 2x Бег / Тянуть строй){queueSuffix}";
                    _cachedHoverColor = MoveColor;
                }
            }

            OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, _cachedHoverLabel, _cachedHoverColor, pointerPos));
        }
    }
}
