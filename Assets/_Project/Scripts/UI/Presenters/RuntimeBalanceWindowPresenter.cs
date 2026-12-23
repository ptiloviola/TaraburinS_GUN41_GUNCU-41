using System;
using System.Collections.Generic;
using UnityEngine;
using WolfPack.Infrastructure.Balance;
using WolfPack.Input;
using WolfPack.Movement;
using WolfPack.UI.Views;
using WolfPack.Units;
using WolfPack.Units.Vfx;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.UI.Presenters
{
    public sealed class RuntimeBalanceWindowPresenter : IInitializable, IDisposable
    {
        private static readonly Color InfoColor = new Color(0.75f, 0.85f, 0.95f, 1f);
        private static readonly Color SuccessColor = new Color(0.45f, 0.95f, 0.55f, 1f);
        private static readonly Color WarningColor = new Color(1f, 0.78f, 0.35f, 1f);

        private readonly RuntimeBalanceWindowView _windowView;
        private readonly ControlHudView _hudView;
        private readonly IInputService _inputService;
        private readonly RuntimeBalanceService _balanceService;
        private readonly List<BoundSliderRow> _rows = new List<BoundSliderRow>(48);

        private int _activeTabIndex;

        public RuntimeBalanceWindowPresenter(
            RuntimeBalanceWindowView windowView,
            IInputService inputService,
            RuntimeBalanceService balanceService,
            [Inject(Optional = true)] ControlHudView hudView = null)
        {
            _windowView = windowView != null ? windowView : throw new ArgumentNullException(nameof(windowView));
            _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _hudView = hudView;
        }

        public void Initialize()
        {
            _inputService.OnBalanceWindowHotkeyPressed += ToggleWindow;
            if (_hudView != null) _hudView.OnBalanceWindowClicked += ToggleWindow;
            _windowView.OnTabSelected += HandleTabSelected;
            _windowView.OnSaveToSoClicked += HandleSaveToSo;
            _windowView.OnResetToSoClicked += HandleResetToSo;
            _windowView.OnCloseClicked += HandleClose;

            BuildSliderRows();
            _windowView.SetActiveTab(0);
            _windowView.SetVisible(false);

            bool canSave = _balanceService.CanSaveToAssets;
            _windowView.SetSaveButtonInteractable(
                canSave,
                canSave ? "Переписать SO конфиги" : "SO запись (только Editor)");
            _windowView.SetStatusMessage("Изменения применяются в реальном времени (SO не изменены)", InfoColor);
        }

        public void Dispose()
        {
            _inputService.OnBalanceWindowHotkeyPressed -= ToggleWindow;
            if (_hudView != null) _hudView.OnBalanceWindowClicked -= ToggleWindow;
            _windowView.OnTabSelected -= HandleTabSelected;
            _windowView.OnSaveToSoClicked -= HandleSaveToSo;
            _windowView.OnResetToSoClicked -= HandleResetToSo;
            _windowView.OnCloseClicked -= HandleClose;

            for (int i = 0; i < _rows.Count; i++)
            {
                _rows[i].Dispose();
            }

            _rows.Clear();
        }

        private void ToggleWindow()
        {
            bool nextVisible = !_windowView.IsVisible;
            if (nextVisible)
            {
                SyncAllSlidersFromService();
                _windowView.SetActiveTab(_activeTabIndex);
            }

            _windowView.SetVisible(nextVisible);
        }

        private void HandleClose()
        {
            _windowView.SetVisible(false);
        }

        private void HandleTabSelected(int tabIndex)
        {
            _activeTabIndex = tabIndex;
            _windowView.SetActiveTab(tabIndex);
        }

        private void HandleSaveToSo()
        {
            if (_balanceService.SaveToScriptableObjects())
            {
                _windowView.SetStatusMessage("SO конфиги успешно перезаписаны!", SuccessColor);
            }
            else
            {
                _windowView.SetStatusMessage("Запись в SO доступна только в Unity Editor.", WarningColor);
            }
        }

        private void HandleResetToSo()
        {
            _balanceService.ResetToBlueprints();
            SyncAllSlidersFromService();
            _windowView.SetStatusMessage("Параметры сброшены к значениям из SO конфигов.", InfoColor);
        }

        private void SyncAllSlidersFromService()
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                _rows[i].SyncFromService(_balanceService);
            }
        }

        private void BuildSliderRows()
        {
            // ==================== Tab 0: Движение ====================
            _windowView.CreateSectionHeader(0, "ОСНОВНЫЕ: СКОРОСТИ, БЕГ НА ПРОСТОРЕ И ЛАПЫ", true);
            AddWolfSlider(0, "Скорость шага / патруля", 0.8f, 6f, "0.0", " м/с",
                b => b.PatrolWalkSpeed, (ref WolfBalanceData b, float v) => b.PatrolWalkSpeed = v, true);
            AddWolfSlider(0, "Скорость бега (галоп)", 3f, 14f, "0.0", " м/с",
                b => b.SprintRunSpeed, (ref WolfBalanceData b, float v) => b.SprintRunSpeed = v, true);
            AddWolfSlider(0, "Простор для бега (м)", 4f, 15f, "0.0", " м",
                b => b.SprintClearSpaceDistance, (ref WolfBalanceData b, float v) => b.SprintClearSpaceDistance = v, true);
            AddWolfSlider(0, "Безопасный угол на бегу (°)", 12f, 65f, "0", "°",
                b => b.SprintSafeTurnAngle, (ref WolfBalanceData b, float v) => b.SprintSafeTurnAngle = v, true);
            AddWolfSlider(0, "Сброс скорости в дуге", 0f, 0.75f, "0.00", "",
                b => b.TurnSlowdownMax, (ref WolfBalanceData b, float v) => b.TurnSlowdownMax = v, true);
            AddWolfSlider(0, "Скорость манёвра (множ. шага)", 0.85f, 1.75f, "0.00", "x",
                b => b.ManeuverWalkSpeedMultiplier, (ref WolfBalanceData b, float v) => b.ManeuverWalkSpeedMultiplier = v, true);
            AddWolfSlider(0, "Порог толпы для перехода на шаг", 0.3f, 2.8f, "0.00", "",
                b => b.SprintCrowdCongestionLimit, (ref WolfBalanceData b, float v) => b.SprintCrowdCongestionLimit = v, true);
            AddWolfSlider(0, "Удержание аллюра бег/шаг", 0.2f, 2.0f, "0.00", " с",
                b => b.GaitHoldDuration, (ref WolfBalanceData b, float v) => b.GaitHoldDuration = v, true);
            AddWolfSlider(0, "Темп лап (Шаг)", 0.4f, 2.5f, "0.00", "x",
                b => b.WalkAnimSpeedScale, (ref WolfBalanceData b, float v) => b.WalkAnimSpeedScale = v, true);
            AddWolfSlider(0, "Темп лап (Бег)", 0.4f, 2.5f, "0.00", "x",
                b => b.RunAnimSpeedScale, (ref WolfBalanceData b, float v) => b.RunAnimSpeedScale = v, true);
            AddWolfSlider(0, "Поворот на шаге (°/с)", 45f, 260f, "0", "°/с",
                b => b.AngularTurnSpeed, (ref WolfBalanceData b, float v) => b.AngularTurnSpeed = v, true);
            AddWolfSlider(0, "Ускорение (м/с²)", 3f, 25f, "0.0", "",
                b => b.MoveAcceleration, (ref WolfBalanceData b, float v) => b.MoveAcceleration = v, true);
            AddWolfSlider(0, "Дистанция торможения (м)", 3.0f, 12.0f, "0.0", " м",
                b => b.ObstacleBrakeDistance > 0.1f ? b.ObstacleBrakeDistance : 6.5f,
                (ref WolfBalanceData b, float v) => b.ObstacleBrakeDistance = v, true);
            AddWolfSlider(0, "Отступ от стен (м)", 0.15f, 0.90f, "0.00", " м",
                b => b.CornerWallOffset > 0.05f ? b.CornerWallOffset : 0.35f,
                (ref WolfBalanceData b, float v) => b.CornerWallOffset = v, true);
            AddWolfSlider(0, "Плавность торможения", 3.0f, 18.0f, "0.0", " м/с²",
                b => b.CornerBrakeDeceleration > 0.1f ? b.CornerBrakeDeceleration : 8.0f,
                (ref WolfBalanceData b, float v) => b.CornerBrakeDeceleration = v, true);
            AddWolfSlider(0, "Плавность шаг → бег", 2.0f, 15.0f, "0.0", " м/с²",
                b => b.SprintTransitionRate > 0.1f ? b.SprintTransitionRate : 5.0f,
                (ref WolfBalanceData b, float v) => b.SprintTransitionRate = v, true);

            _windowView.CreateSectionHeader(0, "ПОЛНЫЙ РАЗВОРОТ 180° И СИНХРОНИЗАЦИЯ ЛАП", true);
            AddWolfSlider(0, "Радиус разворота с места (м)", 0.25f, 1.60f, "0.00", " м",
                b => b.StandstillUturnRadius > 0.05f ? b.StandstillUturnRadius : 0.55f,
                (ref WolfBalanceData b, float v) =>
                {
                    b.StandstillUturnRadius = v;
                    if (b.MovingUturnRadius > 0.05f && b.MovingUturnRadius < v) b.MovingUturnRadius = v;
                }, true);
            AddWolfSlider(0, "Радиус разворота с ходу (м)", 0.50f, 2.80f, "0.00", " м",
                b => b.MovingUturnRadius > 0.05f ? b.MovingUturnRadius : 1.00f,
                (ref WolfBalanceData b, float v) =>
                {
                    b.MovingUturnRadius = v;
                    if (b.StandstillUturnRadius > v) b.StandstillUturnRadius = v;
                }, true);
            AddWolfSlider(0, "Угловая скорость разворота (°/с)", 60f, 155f, "0", "°/с",
                b => b.UturnAngularSpeed > 10f ? b.UturnAngularSpeed : 110f,
                (ref WolfBalanceData b, float v) => b.UturnAngularSpeed = v, true);
            AddWolfSlider(0, "Темп лап в развороте (множ.)", 0.50f, 2.20f, "0.00", "x",
                b => b.UturnAnimSpeedScale > 0.1f ? b.UturnAnimSpeedScale : 1.15f,
                (ref WolfBalanceData b, float v) => b.UturnAnimSpeedScale = v, true);
            AddWolfSlider(0, "Плавность смеш. клипов (с)", 0.04f, 0.35f, "0.00", " с",
                b => b.LocomotionTurnDampTime > 0.02f ? b.LocomotionTurnDampTime : 0.12f,
                (ref WolfBalanceData b, float v) => b.LocomotionTurnDampTime = v, true);

            _windowView.CreateSectionHeader(0, "МАНЁВРЫ: РАЗВОРОТЫ НА МЕСТЕ (PIVOT 90/180)", true);
            AddWolfSlider(0, "Мин. угол Pivot_90 (°)", 40f, 115f, "0", "°",
                b => b.Pivot90MinAngleDeg > 1f ? b.Pivot90MinAngleDeg : 65f,
                (ref WolfBalanceData b, float v) =>
                {
                    b.Pivot90MinAngleDeg = v;
                    if (b.Pivot180MinAngleDeg > 1f && b.Pivot180MinAngleDeg < v + 15f)
                        b.Pivot180MinAngleDeg = Mathf.Min(165f, v + 15f);
                }, true);
            AddWolfSlider(0, "Мин. угол Pivot_180 (°)", 110f, 165f, "0", "°",
                b => b.Pivot180MinAngleDeg > 1f ? b.Pivot180MinAngleDeg : 132f,
                (ref WolfBalanceData b, float v) =>
                {
                    b.Pivot180MinAngleDeg = v;
                    if (b.Pivot90MinAngleDeg > v - 15f)
                        b.Pivot90MinAngleDeg = Mathf.Max(40f, v - 15f);
                }, true);
            AddWolfSlider(0, "Макс. скорость входа в Pivot", 0.3f, 3.0f, "0.00", " м/с",
                b => b.PivotMaxEntrySpeed > 0.05f ? b.PivotMaxEntrySpeed : 1.15f,
                (ref WolfBalanceData b, float v) => b.PivotMaxEntrySpeed = v, true);
            AddWolfSlider(0, "Кулдаун между Pivot (с)", 0.2f, 4.0f, "0.00", " с",
                b => b.PivotCooldownSeconds > 0.05f ? b.PivotCooldownSeconds : 1.25f,
                (ref WolfBalanceData b, float v) => b.PivotCooldownSeconds = v, true);
            AddWolfSlider(0, "Лимит тесноты для Pivot", 0.05f, 1.5f, "0.00", "",
                b => b.PivotMaxCongestion > 0.01f ? b.PivotMaxCongestion : 0.35f,
                (ref WolfBalanceData b, float v) => b.PivotMaxCongestion = v, true);
            AddWolfSlider(0, "Конус взгляда блуждания (±°)", 25f, 180f, "0", "°",
                b => b.WanderForwardConeDeg > 5f ? b.WanderForwardConeDeg : 65f,
                (ref WolfBalanceData b, float v) => b.WanderForwardConeDeg = v, true);

            _windowView.CreateSectionHeader(0, "МАНЁВРЫ: ТОРМОЖЕНИЕ (BRAKE2WALK / SKID)", true);
            AddWolfSlider(0, "Мин. галоп для BrakeToWalk", 4.0f, 9.5f, "0.0", " м/с",
                b => b.BrakeToWalkMinSpeed > 0.5f ? b.BrakeToWalkMinSpeed : 6.2f,
                (ref WolfBalanceData b, float v) => b.BrakeToWalkMinSpeed = v, true);
            AddWolfSlider(0, "Дистанция BrakeToWalk до цели", 1.8f, 7.0f, "0.00", " м",
                b => b.BrakeToWalkApproachDistance > 0.5f ? b.BrakeToWalkApproachDistance : 3.85f,
                (ref WolfBalanceData b, float v) => b.BrakeToWalkApproachDistance = v, true);
            AddWolfSlider(0, "Длит. гашения BrakeToWalk", 0.25f, 0.72f, "0.00", " с",
                b => b.BrakeToWalkDecelDuration > 0.05f ? b.BrakeToWalkDecelDuration : 0.56f,
                (ref WolfBalanceData b, float v) => b.BrakeToWalkDecelDuration = v, true);
            AddWolfSlider(0, "Скорость выхода в шаг", 1.4f, 3.6f, "0.00", " м/с",
                b => b.BrakeToWalkExitSpeed > 0.5f ? b.BrakeToWalkExitSpeed : 2.35f,
                (ref WolfBalanceData b, float v) => b.BrakeToWalkExitSpeed = v, true);
            AddWolfSlider(0, "Угол реверса для юза Skid", 95f, 175f, "0", "°",
                b => b.SkidReversalAngleDeg > 10f ? b.SkidReversalAngleDeg : 135f,
                (ref WolfBalanceData b, float v) => b.SkidReversalAngleDeg = v, true);

            _windowView.CreateSectionHeader(0, "МАНЁВРЫ: УКЛОНЕНИЯ И ОБНЮХИВАНИЕ (v1.1)", true);
            AddWolfSlider(0, "Мин. удар для отпрыжки SideHop", 0.7f, 3.5f, "0.00", " м/с",
                b => b.SideHopMinImpactSpeed > 0.1f ? b.SideHopMinImpactSpeed : 1.35f,
                (ref WolfBalanceData b, float v) => b.SideHopMinImpactSpeed = v, true);
            AddWolfSlider(0, "Сила/дальность прыжка SideHop", 0.4f, 2.2f, "0.00", "x",
                b => b.SideHopLeapScale > 0.1f ? b.SideHopLeapScale : 1.0f,
                (ref WolfBalanceData b, float v) => b.SideHopLeapScale = v, true);
            AddWolfSlider(0, "Кулдаун между SideHop", 0.2f, 2.5f, "0.00", " с",
                b => b.SideHopCooldownSeconds > 0.05f ? b.SideHopCooldownSeconds : 0.65f,
                (ref WolfBalanceData b, float v) => b.SideHopCooldownSeconds = v, true);
            AddWolfSlider(0, "Порог переступа SideStep", 0.10f, 0.80f, "0.00", " м/с",
                b => b.SideStepEnterSpeed > 0.02f ? b.SideStepEnterSpeed : 0.22f,
                (ref WolfBalanceData b, float v) => b.SideStepEnterSpeed = v, true);
            AddWolfSlider(0, "Удержание стороны SideStep", 0.15f, 1.0f, "0.00", " с",
                b => b.SideStepHoldDuration > 0.05f ? b.SideStepHoldDuration : 0.40f,
                (ref WolfBalanceData b, float v) => b.SideStepHoldDuration = v, true);
            AddWolfSlider(0, "Шанс Sniff_Walk в блуждании", 0f, 1f, "0.00", "",
                b => b.SniffWalkChance,
                (ref WolfBalanceData b, float v) => b.SniffWalkChance = v, true);

            _windowView.CreateSectionHeader(0, "ЖИВОСТЬ СТАИ: ВОЛНА РЕАКЦИИ И ФАЗЫ ЛАП (1.5)", true);
            AddWolfSlider(0, "Макс. задержка волны приказа", 0f, 0.60f, "0.00", " с",
                b => b.MaxReactionDelay,
                (ref WolfBalanceData b, float v) =>
                {
                    b.MaxReactionDelay = v;
                    if (b.AlphaReactionDelayMax > v) b.AlphaReactionDelayMax = v;
                }, true);
            AddWolfSlider(0, "Макс. задержка Альфы", 0f, 0.25f, "0.00", " с",
                b => b.AlphaReactionDelayMax,
                (ref WolfBalanceData b, float v) => b.AlphaReactionDelayMax = Mathf.Min(v, b.MaxReactionDelay), true);
            AddWolfSlider(0, "Вес дистанции в волне (0=случ.)", 0f, 1f, "0.00", "",
                b => b.ReactionWaveSpatialWeight,
                (ref WolfBalanceData b, float v) => b.ReactionWaveSpatialWeight = v, true);
            AddWolfSlider(0, "Приоритет ранга в реакции", 0f, 1f, "0.00", "",
                b => b.ReactionRankPriority,
                (ref WolfBalanceData b, float v) => b.ReactionRankPriority = v, true);
            AddWolfSlider(0, "Рассинхрон фаз лап (0..1)", 0f, 1f, "0.00", "",
                b => b.GaitPhaseDesyncAmount,
                (ref WolfBalanceData b, float v) => b.GaitPhaseDesyncAmount = v, true);
            AddWolfSlider(0, "Разброс каденции лап (±)", 0f, 0.20f, "0.00", "",
                b => b.IndividualCadenceSpread,
                (ref WolfBalanceData b, float v) => b.IndividualCadenceSpread = v, true);

            _windowView.CreateSectionHeader(0, "ВЗГЛЯД ГОЛОВОЙ И НАКЛОН КОРПУСА (1.5b)", true);
            AddWolfSlider(0, "Макс. угол взгляда Yaw (0=выкл)", 0f, 65f, "0", "°",
                b => b.HeadLookMaxYawDeg,
                (ref WolfBalanceData b, float v) => b.HeadLookMaxYawDeg = v, true);
            AddWolfSlider(0, "Макс. взгляд ВВЕРХ (Pitch Up)", 0f, 35f, "0", "°",
                b => b.HeadLookMaxPitchUpDeg > 0.5f ? b.HeadLookMaxPitchUpDeg : 20f,
                (ref WolfBalanceData b, float v) => b.HeadLookMaxPitchUpDeg = v, true);
            AddWolfSlider(0, "Макс. взгляд ВНИЗ (Pitch Down)", 0f, 45f, "0", "°",
                b => b.HeadLookMaxPitchDownDeg > 0.5f ? b.HeadLookMaxPitchDownDeg : 30f,
                (ref WolfBalanceData b, float v) => b.HeadLookMaxPitchDownDeg = v, true);
            AddWolfSlider(0, "Подъём головы на низких позах", 0f, 40f, "0", "°",
                b => b.HeadLookLowPoseMaxLiftDeg > 0.5f ? b.HeadLookLowPoseMaxLiftDeg : 16f,
                (ref WolfBalanceData b, float v) => b.HeadLookLowPoseMaxLiftDeg = v, true);
            AddWolfSlider(0, "Доля поворота шеи (Neck/Head)", 0f, 0.70f, "0.00", "",
                b => b.HeadLookNeckShare,
                (ref WolfBalanceData b, float v) => b.HeadLookNeckShare = v, true);
            AddWolfSlider(0, "Скорость поворота головы", 2f, 16f, "0.0", "",
                b => b.HeadLookResponsiveness > 0.5f ? b.HeadLookResponsiveness : 7.5f,
                (ref WolfBalanceData b, float v) => b.HeadLookResponsiveness = v, true);
            AddWolfSlider(0, "Дистанция LOD взгляда (м)", 0f, 90f, "0", " м",
                b => b.HeadLookLodDistanceMeters,
                (ref WolfBalanceData b, float v) => b.HeadLookLodDistanceMeters = v, true);
            AddWolfSlider(0, "Лимит волков со взглядом", 0f, 120f, "0", " шт",
                b => b.HeadLookMaxActiveWolves,
                (ref WolfBalanceData b, float v) => b.HeadLookMaxActiveWolves = Mathf.RoundToInt(v), true);
            AddWolfSlider(0, "Наклон корпуса разгон/тормоз", 0f, 10f, "0.0", "°",
                b => b.BodyPitchLeanMaxDegrees,
                (ref WolfBalanceData b, float v) => b.BodyPitchLeanMaxDegrees = v, true);

            _windowView.CreateSectionHeader(0, "АДАПТАЦИЯ К РЕЛЬЕФУ ХОЛМОВ (1.5c)", true);
            AddWolfSlider(0, "Наклон корпуса на холмах (0=выкл)", 0f, 1f, "0.00", "",
                b => b.SlopeAlignmentStrength,
                (ref WolfBalanceData b, float v) => b.SlopeAlignmentStrength = v, true);
            AddWolfSlider(0, "Макс. угол наклона по рельефу", 0f, 35f, "0", "°",
                b => b.SlopeAlignmentMaxDeg > 0.5f ? b.SlopeAlignmentMaxDeg : 28f,
                (ref WolfBalanceData b, float v) => b.SlopeAlignmentMaxDeg = v, true);

            _windowView.CreateSectionHeader(0, "ПРОЦЕДУРНАЯ ПЛАСТИКА: СПИНА И ХВОСТ (1.5d)", true);
            AddWolfSlider(0, "Изгиб Spine_1 в дуге (0=выкл)", 0f, 1f, "0.00", "",
                b => b.SpineBendStrength,
                (ref WolfBalanceData b, float v) => b.SpineBendStrength = v, true);
            AddWolfSlider(0, "Макс. угол Spine_1 (Yaw)", 0f, 18f, "0.0", "°",
                b => b.SpineBendMaxYawDeg > 0.5f ? b.SpineBendMaxYawDeg : 10f,
                (ref WolfBalanceData b, float v) => b.SpineBendMaxYawDeg = v, true);
            AddWolfSlider(0, "Живой хвост Tail_1/2 (0=выкл)", 0f, 1f, "0.00", "",
                b => b.TailPlasticityStrength,
                (ref WolfBalanceData b, float v) => b.TailPlasticityStrength = v, true);

            _windowView.CreateSectionHeader(0, "ТОНКИЕ: ДУГИ, РАЗВОРОТЫ И УГЛЫ", false);
            AddWolfSlider(0, "Поворот на бегу (множ.)", 0.25f, 1f, "0.00", "x",
                b => b.RunTurnRateMultiplier, (ref WolfBalanceData b, float v) => b.RunTurnRateMultiplier = v);
            AddWolfSlider(0, "Угол разворота на месте", 35f, 130f, "0", "°",
                b => b.PivotStopAngleDegrees, (ref WolfBalanceData b, float v) => b.PivotStopAngleDegrees = v);
            AddWolfSlider(0, "Угол выхода из разворота", 10f, 65f, "0", "°",
                b => b.PivotExitAngleDegrees, (ref WolfBalanceData b, float v) => b.PivotExitAngleDegrees = v);
            AddWolfSlider(0, "Скорость разворота (°/с)", 90f, 320f, "0", "°/с",
                b => b.PivotInPlaceTurnSpeed, (ref WolfBalanceData b, float v) => b.PivotInPlaceTurnSpeed = v);
            AddWolfSlider(0, "Темп лап (Разворот)", 0.7f, 2.4f, "0.00", "x",
                b => b.PivotAnimSpeedScale, (ref WolfBalanceData b, float v) => b.PivotAnimSpeedScale = v);
            AddWolfSlider(0, "Инерция входа в поворот", 1.5f, 12f, "0.0", "",
                b => b.TurnInertiaResponsiveness, (ref WolfBalanceData b, float v) => b.TurnInertiaResponsiveness = v);
            AddWolfSlider(0, "Чувствительность изгиба", 0.4f, 2f, "0.00", "x",
                b => b.TurnAnimSensitivity, (ref WolfBalanceData b, float v) => b.TurnAnimSensitivity = v);
            AddWolfSlider(0, "Ускорение лап в дуге", 0f, 1f, "0.00", "",
                b => b.TurnCadenceBoostMax, (ref WolfBalanceData b, float v) => b.TurnCadenceBoostMax = v);
            AddWolfSlider(0, "Крен корпуса в повороте", 0f, 15f, "0.0", "°",
                b => b.TurnBankMaxDegrees, (ref WolfBalanceData b, float v) => b.TurnBankMaxDegrees = v);

            _windowView.CreateSectionHeader(0, "ТОНКИЕ: ПАТРУЛЬ, ПРИКАЗЫ И ВОЙ", false);
            AddWolfSlider(0, "Радиус патруля (м)", 4f, 35f, "0.0", " м",
                b => b.PatrolRadius, (ref WolfBalanceData b, float v) => b.PatrolRadius = v);
            AddWolfSlider(0, "Ожидание после приказа (мин)", 0.5f, 15f, "0.0", " с",
                b => b.PostCommandIdleMinDuration, (ref WolfBalanceData b, float v) =>
                {
                    b.PostCommandIdleMinDuration = v;
                    if (b.PostCommandIdleMaxDuration < v + 0.5f) b.PostCommandIdleMaxDuration = v + 0.5f;
                });
            AddWolfSlider(0, "Ожидание после приказа (макс)", 1f, 25f, "0.0", " с",
                b => b.PostCommandIdleMaxDuration, (ref WolfBalanceData b, float v) =>
                {
                    b.PostCommandIdleMaxDuration = v;
                    if (b.PostCommandIdleMinDuration > v) b.PostCommandIdleMinDuration = v;
                });
            AddWolfSlider(0, "Пауза в патруле (мин)", 0.5f, 10f, "0.0", " с",
                b => b.IdleMinDuration, (ref WolfBalanceData b, float v) =>
                {
                    b.IdleMinDuration = v;
                    if (b.IdleMaxDuration < v) b.IdleMaxDuration = v;
                });
            AddWolfSlider(0, "Пауза в патруле (макс)", 1f, 15f, "0.0", " с",
                b => b.IdleMaxDuration, (ref WolfBalanceData b, float v) =>
                {
                    b.IdleMaxDuration = v;
                    if (b.IdleMinDuration > v) b.IdleMinDuration = v;
                });
            AddWolfSlider(0, "Радиус агро Attack-Move", 3f, 20f, "0.0", " м",
                b => b.AttackMoveAggroRadius, (ref WolfBalanceData b, float v) => b.AttackMoveAggroRadius = v);
            AddWolfSlider(0, "Радиус волны тревожного воя", 6f, 65f, "0.0", " м",
                b => b.HowlAlertRadius > 1f ? b.HowlAlertRadius : 26f, (ref WolfBalanceData b, float v) => b.HowlAlertRadius = v);
            AddWolfSlider(0, "Скорость волны воя", 5f, 45f, "0.0", " м/с",
                b => b.HowlAlertWaveSpeed > 1f ? b.HowlAlertWaveSpeed : 18f, (ref WolfBalanceData b, float v) => b.HowlAlertWaveSpeed = v);
            AddWolfSlider(0, "Задержка воя при тупике", 0.5f, 12f, "0.0", " с",
                b => b.TrappedHowlDelaySeconds, (ref WolfBalanceData b, float v) => b.TrappedHowlDelaySeconds = v);
            AddWolfSlider(0, "Длительность воя", 0.8f, 8f, "0.0", " с",
                b => b.VictoryHowlDuration, (ref WolfBalanceData b, float v) => b.VictoryHowlDuration = v);

            // ==================== Tab 1: Ранг и Иерархия ====================
            _windowView.CreateSectionHeader(1, "ОСНОВНЫЕ: ИЕРАРХИЯ И ВЛИЯНИЕ РАНГА", true);
            AddWolfSlider(1, "Порог ранга Альфы", 50f, 95f, "0", "",
                b => b.AlphaRankThreshold, (ref WolfBalanceData b, float v) => b.AlphaRankThreshold = v, true);
            AddWolfSlider(1, "Бонус скорости от ранга", 0f, 0.8f, "0.00", "",
                b => b.RankSpeedBonusMax, (ref WolfBalanceData b, float v) => b.RankSpeedBonusMax = v, true);
            AddWolfSlider(1, "Бонус урона от ранга", 0f, 2.5f, "0.00", "",
                b => b.RankDamageBonusMax, (ref WolfBalanceData b, float v) => b.RankDamageBonusMax = v, true);
            AddWolfSlider(1, "Таяние ранга (/сек)", 0f, 3f, "0.00", "",
                b => b.DominanceDecayPerSecond, (ref WolfBalanceData b, float v) => b.DominanceDecayPerSecond = v, true);
            AddWolfSlider(1, "Ранг за победу в дуэли", 0f, 40f, "0.0", "",
                b => b.DominancePerDuelWin, (ref WolfBalanceData b, float v) => b.DominancePerDuelWin = v, true);

            _windowView.CreateSectionHeader(1, "ТОНКИЕ: ДЕТАЛИ НАЧИСЛЕНИЯ И ГОЛОДА", false);
            AddWolfSlider(1, "Порог голода для таяния", 5f, 70f, "0", "%",
                b => b.HungryDecaySatietyThreshold, (ref WolfBalanceData b, float v) => b.HungryDecaySatietyThreshold = v);
            AddWolfSlider(1, "Множитель таяния при голоде", 1f, 6f, "0.0", "x",
                b => b.HungryDominanceDecayMultiplier, (ref WolfBalanceData b, float v) => b.HungryDominanceDecayMultiplier = v);
            AddWolfSlider(1, "Бонус урона от сытости", 0f, 1f, "0.00", "",
                b => b.SatietyDamageBonusMax, (ref WolfBalanceData b, float v) => b.SatietyDamageBonusMax = v);
            AddWolfSlider(1, "Бонус размера Альфы", 0f, 0.3f, "0.00", "",
                b => b.AlphaVisualScaleBonus, (ref WolfBalanceData b, float v) => b.AlphaVisualScaleBonus = v);
            AddWolfSlider(1, "Ранг за убийство в дуэли", 0f, 60f, "0.0", "",
                b => b.DominancePerDuelKillBonus, (ref WolfBalanceData b, float v) => b.DominancePerDuelKillBonus = v);
            AddWolfSlider(1, "Ранг за удар по цели", 0f, 15f, "0.0", "",
                b => b.DominancePerAttackHit, (ref WolfBalanceData b, float v) => b.DominancePerAttackHit = v);
            AddWolfSlider(1, "Ранг за еду (/сек)", 0f, 10f, "0.0", "",
                b => b.DominancePerEatSecond, (ref WolfBalanceData b, float v) => b.DominancePerEatSecond = v);

            _windowView.CreateSectionHeader(1, "АНИМАЦИИ СНА, ЗИМНЕГО IDLE И СОЦИУМА (ФАЗА 4)", true);
            AddWolfSlider(1, "Свёрнутый сон (мин, с)", 4f, 20f, "0.0", " с",
                b => b.SleepCurlDurationMin > 0.5f ? b.SleepCurlDurationMin : 10f,
                (ref WolfBalanceData b, float v) =>
                {
                    b.SleepCurlDurationMin = v;
                    if (b.SleepCurlDurationMax < v + 1f) b.SleepCurlDurationMax = v + 1f;
                }, true);
            AddWolfSlider(1, "Свёрнутый сон (макс, с)", 6f, 24f, "0.0", " с",
                b => b.SleepCurlDurationMax > 0.5f ? b.SleepCurlDurationMax : 15f,
                (ref WolfBalanceData b, float v) =>
                {
                    b.SleepCurlDurationMax = v;
                    if (b.SleepCurlDurationMin > v) b.SleepCurlDurationMin = v;
                }, true);
            AddWolfSlider(1, "Шанс отряхнуться после сна", 0f, 1f, "0.00", "",
                b => b.PostSleepShakeChance, (ref WolfBalanceData b, float v) => b.PostSleepShakeChance = v, true);
            AddWolfSlider(1, "Шанс рытья снега в Idle", 0f, 1f, "0.00", "",
                b => b.IdleDigSnowChance, (ref WolfBalanceData b, float v) => b.IdleDigSnowChance = v, true);
            AddWolfSlider(1, "Длит. рытья снега (мин, с)", 1.0f, 6.0f, "0.0", " с",
                b => b.IdleDigSnowDurationMin > 0.2f ? b.IdleDigSnowDurationMin : 2.15f,
                (ref WolfBalanceData b, float v) =>
                {
                    b.IdleDigSnowDurationMin = v;
                    if (b.IdleDigSnowDurationMax < v + 0.3f) b.IdleDigSnowDurationMax = v + 0.3f;
                }, true);
            AddWolfSlider(1, "Длит. рытья снега (макс, с)", 1.5f, 8.0f, "0.0", " с",
                b => b.IdleDigSnowDurationMax > 0.2f ? b.IdleDigSnowDurationMax : 3.30f,
                (ref WolfBalanceData b, float v) =>
                {
                    b.IdleDigSnowDurationMax = v;
                    if (b.IdleDigSnowDurationMin > v) b.IdleDigSnowDurationMin = v;
                }, true);
            AddWolfSlider(1, "Шанс отряхивания в Idle", 0f, 1f, "0.00", "",
                b => b.IdleShakeOffSnowChance, (ref WolfBalanceData b, float v) => b.IdleShakeOffSnowChance = v, true);
            AddWolfSlider(1, "Интервал соц. сценок (с)", 0.4f, 8.0f, "0.0", " с",
                b => b.SocialCheckInterval > 0.1f ? b.SocialCheckInterval : 1.6f,
                (ref WolfBalanceData b, float v) => b.SocialCheckInterval = v, true);
            AddWolfSlider(1, "Дистанция соц. сценок (м)", 1.5f, 8.0f, "0.0", " м",
                b => b.SocialTriggerDistance > 0.5f ? b.SocialTriggerDistance : 3.8f,
                (ref WolfBalanceData b, float v) => b.SocialTriggerDistance = v, true);
            AddWolfSlider(1, "Кулдаун соц. сценок (с)", 1.0f, 30.0f, "0.0", " с",
                b => b.SocialCooldown > 0.5f ? b.SocialCooldown : 7.0f,
                (ref WolfBalanceData b, float v) => b.SocialCooldown = v, true);
            AddWolfSlider(1, "Разница ранга для запугивания", 5f, 60f, "0", "",
                b => b.SocialRankDiffThreshold > 1f ? b.SocialRankDiffThreshold : 22f,
                (ref WolfBalanceData b, float v) => b.SocialRankDiffThreshold = v, true);
            AddWolfSlider(1, "Шанс запугивания Альфой", 0f, 1f, "0.00", "",
                b => b.SocialIntimidateChance, (ref WolfBalanceData b, float v) => b.SocialIntimidateChance = v, true);
            AddWolfSlider(1, "Порог ранга для дрожи (4.6с)", 15f, 80f, "0", "",
                b => b.SocialTrembleRankDiff > 1f ? b.SocialTrembleRankDiff : 40f,
                (ref WolfBalanceData b, float v) => b.SocialTrembleRankDiff = v, true);
            AddWolfSlider(1, "Шанс поклона к игре (PlayBow)", 0f, 1f, "0.00", "",
                b => b.SocialPlayBowChance, (ref WolfBalanceData b, float v) => b.SocialPlayBowChance = v, true);
            AddWolfSlider(1, "Шанс хорового воя стаи", 0f, 1f, "0.00", "",
                b => b.ChorusHowlChance, (ref WolfBalanceData b, float v) => b.ChorusHowlChance = v, true);
            AddWolfSlider(1, "Радиус хорового воя (м)", 4f, 35f, "0.0", " м",
                b => b.ChorusHowlRadius > 1f ? b.ChorusHowlRadius : 15f,
                (ref WolfBalanceData b, float v) => b.ChorusHowlRadius = v, true);
            AddWolfSlider(1, "Макс. подпевающих в хоре", 0f, 12f, "0", " шт",
                b => b.ChorusHowlMaxResponders,
                (ref WolfBalanceData b, float v) => b.ChorusHowlMaxResponders = Mathf.RoundToInt(v), true);
            AddWolfSlider(1, "Шанс сольного воя Альфы", 0f, 0.5f, "0.00", "",
                b => b.AmbientAlphaHowlChance, (ref WolfBalanceData b, float v) => b.AmbientAlphaHowlChance = v, true);

            // ==================== Tab 2: Бой, Голод и Отдых ====================
            _windowView.CreateSectionHeader(2, "ОСНОВНЫЕ: СТЫЧКИ, УРОН И ГОЛОД", true);
            AddWolfSlider(2, "Базовый шанс стычки (0 = мир)", 0f, 1f, "0.00", "",
                b => b.DuelChancePerCheck, (ref WolfBalanceData b, float v) => b.DuelChancePerCheck = v, true);
            AddWolfSlider(2, "Злость от голода (множ.)", 1f, 6f, "0.0", "x",
                b => b.HungerAggressionMultiplier, (ref WolfBalanceData b, float v) => b.HungerAggressionMultiplier = v, true);
            AddWolfSlider(2, "Макс. здоровье (HP)", 25f, 300f, "0", " HP",
                b => b.MaxHealth, (ref WolfBalanceData b, float v) => b.MaxHealth = v, true);
            AddWolfSlider(2, "Урон проигравшему в дуэли", 0f, 80f, "0.0", "",
                b => b.DuelLoserDamage, (ref WolfBalanceData b, float v) => b.DuelLoserDamage = v, true);
            AddWolfSlider(2, "Расход сытости (/сек)", 0f, 5f, "0.00", "",
                b => b.HungerDecayPerSecond, (ref WolfBalanceData b, float v) => b.HungerDecayPerSecond = v, true);
            AddWolfSlider(2, "Базовый урон по целям", 2f, 40f, "0.0", "",
                b => b.AttackDamagePerHit, (ref WolfBalanceData b, float v) => b.AttackDamagePerHit = v, true);
            AddWorldTargetsSlider(2, "HP врага (новые враги)", 50f, 2000f, "0", " HP",
                b => b.AttackTargetMaxHealth, (ref WorldTargetsBalanceData b, float v) => b.AttackTargetMaxHealth = v, true);
            AddWorldTargetsSlider(2, "Урон выстрела охотника", 5f, 80f, "0", " HP",
                b => b.HunterShotDamage, (ref WorldTargetsBalanceData b, float v) => b.HunterShotDamage = v, true);
            AddWorldTargetsSlider(2, "Перезарядка охотника", 0.3f, 3.5f, "0.00", " с",
                b => b.HunterFireCooldown, (ref WorldTargetsBalanceData b, float v) => b.HunterFireCooldown = v, true);
            AddWorldTargetsSlider(2, "Дальность стрельбы", 6f, 28f, "0.0", " м",
                b => b.HunterShootRange, (ref WorldTargetsBalanceData b, float v) => b.HunterShootRange = v, true);
            AddWorldTargetsSlider(2, "Отброс волка пулей", 0f, 18f, "0.0", "",
                b => b.HunterKnockbackForce, (ref WorldTargetsBalanceData b, float v) => b.HunterKnockbackForce = v, true);
            AddWorldTargetsSlider(2, "Скорость бега охотника", 1.5f, 10f, "0.0", " м/с",
                b => b.HunterMoveSpeed, (ref WorldTargetsBalanceData b, float v) => b.HunterMoveSpeed = v, true);
            AddWorldTargetsSlider(2, "Скорость отступления охотника", 1.0f, 7f, "0.0", " м/с",
                b => b.HunterBackpedalSpeed, (ref WorldTargetsBalanceData b, float v) => b.HunterBackpedalSpeed = v);
            AddWorldTargetsSlider(2, "Дистанция кайтинга охотника", 4f, 18f, "0.0", " м",
                b => b.HunterKiteDistance, (ref WorldTargetsBalanceData b, float v) => b.HunterKiteDistance = v);
            AddWorldTargetsSlider(2, "Запас еды (новая еда)", 50f, 3000f, "0", "",
                b => b.ResourcePointMaxHealth, (ref WorldTargetsBalanceData b, float v) => b.ResourcePointMaxHealth = v, true);

            _windowView.CreateSectionHeader(2, "ТОНКИЕ: ДУЭЛИ, ЕДА, ЦЕЛИ И ОТДЫХ", false);
            AddWorldTargetsSlider(2, "Радиус кольца врага", 1.5f, 4.5f, "0.00", " м",
                b => b.AttackTargetInteractionRadius, (ref WorldTargetsBalanceData b, float v) => b.AttackTargetInteractionRadius = v);
            AddWorldTargetsSlider(2, "Радиус кольца еды", 1.5f, 4.5f, "0.00", " м",
                b => b.ResourcePointInteractionRadius, (ref WorldTargetsBalanceData b, float v) => b.ResourcePointInteractionRadius = v);
            AddWolfSlider(2, "Шанс победного воя", 0f, 1f, "0.00", "",
                b => b.VictoryHowlChance, (ref WolfBalanceData b, float v) => b.VictoryHowlChance = v);
            AddWolfSlider(2, "Урон победителю в дуэли", 0f, 40f, "0.0", "",
                b => b.DuelWinnerDamage, (ref WolfBalanceData b, float v) => b.DuelWinnerDamage = v);
            AddWolfSlider(2, "Влияние силы на исход дуэли", 0f, 1f, "0.00", "",
                b => b.DuelPowerInfluence, (ref WolfBalanceData b, float v) => b.DuelPowerInfluence = v);
            AddWolfSlider(2, "Дистанция голов в дуэли", 0f, 3f, "0.00", " м",
                b => b.DuelSnoutDistance, (ref WolfBalanceData b, float v) => b.DuelSnoutDistance = v);
            AddWolfSlider(2, "Порог крайнего голода", 5f, 40f, "0", "%",
                b => b.DesperateHungerThreshold, (ref WolfBalanceData b, float v) => b.DesperateHungerThreshold = v);
            AddWolfSlider(2, "Реген HP при сытости (/сек)", 0f, 15f, "0.0", "",
                b => b.HealthRegenWhenSatiatedPerSec, (ref WolfBalanceData b, float v) => b.HealthRegenWhenSatiatedPerSec = v);
            AddWolfSlider(2, "Питательность еды (/сек)", 5f, 50f, "0.0", "",
                b => b.SatietyPerEatSecond, (ref WolfBalanceData b, float v) => b.SatietyPerEatSecond = v);
            AddWolfSlider(2, "Поедание ресурса (/сек)", 2f, 25f, "0.0", "",
                b => b.EatAmountPerSecond, (ref WolfBalanceData b, float v) => b.EatAmountPerSecond = v);
            AddWolfSlider(2, "Шанс лечь после еды", 0f, 1f, "0.00", "",
                b => b.SatiatedRestLieDownChance, (ref WolfBalanceData b, float v) => b.SatiatedRestLieDownChance = v);
            AddWolfSlider(2, "Шанс лечь в простое сытым", 0f, 1f, "0.00", "",
                b => b.SatiatedIdleRestChance, (ref WolfBalanceData b, float v) => b.SatiatedIdleRestChance = v);
            AddWolfSlider(2, "Дистанция отхода сытого", 2f, 16f, "0.0", " м",
                b => b.RestRetreatDistance, (ref WolfBalanceData b, float v) => b.RestRetreatDistance = v);

            // ==================== Tab 3: Стая и Физика ====================
            _windowView.CreateSectionHeader(3, "ОСНОВНЫЕ: СЕПАРАЦИЯ, СТЕНЫ И БЛОКИ", true);
            AddSteeringSlider(3, "Мин. дистанция сепарации", 0.7f, 3.5f, "0.00", " м",
                b => b.MinSeparationDistance, (ref CrowdSteeringBalanceData b, float v) => b.MinSeparationDistance = v, true);
            AddSteeringSlider(3, "Сила расталкивания", 0.5f, 12f, "0.0", "",
                b => b.SeparationWeight, (ref CrowdSteeringBalanceData b, float v) => b.SeparationWeight = v, true);
            AddSteeringSlider(3, "Жёсткость капсул (overlap)", 0.1f, 1f, "0.00", "",
                b => b.HardOverlapResolution, (ref CrowdSteeringBalanceData b, float v) => b.HardOverlapResolution = v, true);
            AddSteeringSlider(3, "Зазор от стен и препятствий", 0f, 1.2f, "0.00", " м",
                b => b.WallClearanceMargin, (ref CrowdSteeringBalanceData b, float v) => b.WallClearanceMargin = v, true);
            AddSteeringSlider(3, "Обзор движ. блоков (м)", 2.5f, 12f, "0.0", " м",
                b => b.DynamicObstacleLookahead, (ref CrowdSteeringBalanceData b, float v) => b.DynamicObstacleLookahead = v, true);
            AddSteeringSlider(3, "Замедление в толпе", 0f, 0.6f, "0.00", "",
                b => b.CrowdSlowdownMax, (ref CrowdSteeringBalanceData b, float v) => b.CrowdSlowdownMax = v, true);
            AddGroupSlider(3, "Интервал в формациях", 1f, 4.5f, "0.0", " м",
                b => b.FormationUnitSpacing, (ref GroupMovementBalanceData b, float v) => b.FormationUnitSpacing = v, true);

            _windowView.CreateSectionHeader(3, "ТОНКИЕ: ОБГОНЫ, АЛЬФЫ И ЖИВОЙ ШУМ", false);
            AddSteeringSlider(3, "Радиус тела (капсула)", 0.3f, 0.85f, "0.00", " м",
                b => b.BodyCapsuleRadius, (ref CrowdSteeringBalanceData b, float v) => b.BodyCapsuleRadius = v);
            AddSteeringSlider(3, "Уступание высшему рангу", 0f, 1f, "0.00", "",
                b => b.DominanceYieldBias, (ref CrowdSteeringBalanceData b, float v) => b.DominanceYieldBias = v);
            AddSteeringSlider(3, "Сила обхода Альф", 0f, 6f, "0.0", "",
                b => b.HighRankAvoidanceWeight, (ref CrowdSteeringBalanceData b, float v) => b.HighRankAvoidanceWeight = v);
            AddSteeringSlider(3, "Радиус обхода Альф", 1.5f, 7f, "0.0", " м",
                b => b.HighRankAvoidanceRadius, (ref CrowdSteeringBalanceData b, float v) => b.HighRankAvoidanceRadius = v);
            AddSteeringSlider(3, "Предиктивный обход", 0f, 6f, "0.0", "",
                b => b.PredictiveAvoidanceWeight, (ref CrowdSteeringBalanceData b, float v) => b.PredictiveAvoidanceWeight = v);
            AddSteeringSlider(3, "Выравнивание в стае", 0f, 3f, "0.00", "",
                b => b.AlignmentWeight, (ref CrowdSteeringBalanceData b, float v) => b.AlignmentWeight = v);
            AddSteeringSlider(3, "Амплитуда блуждания (Perlin)", 0f, 3f, "0.00", "",
                b => b.LateralWanderAmplitude, (ref CrowdSteeringBalanceData b, float v) => b.LateralWanderAmplitude = v);
            AddSteeringSlider(3, "Пульсация скорости (Perlin)", 0f, 0.35f, "0.00", "",
                b => b.SpeedPulseAmplitude, (ref CrowdSteeringBalanceData b, float v) => b.SpeedPulseAmplitude = v);
            AddSteeringSlider(3, "Ускорение на просторе", 0f, 0.35f, "0.00", "",
                b => b.OpenSpaceSpeedBoost, (ref CrowdSteeringBalanceData b, float v) => b.OpenSpaceSpeedBoost = v);
            AddSteeringSlider(3, "Дистанция обгона", 1.5f, 7f, "0.0", " м",
                b => b.OvertakeLookaheadDistance, (ref CrowdSteeringBalanceData b, float v) => b.OvertakeLookaheadDistance = v);
            AddSteeringSlider(3, "Сила манёвра обгона", 0f, 8f, "0.0", "",
                b => b.OvertakeLateralWeight, (ref CrowdSteeringBalanceData b, float v) => b.OvertakeLateralWeight = v);
            AddSteeringSlider(3, "Ширина флангового обхода", 0f, 6f, "0.0", " м",
                b => b.FlankArcOffset, (ref CrowdSteeringBalanceData b, float v) => b.FlankArcOffset = v);
            AddGroupSlider(3, "Сглаживание углов пути", 0.2f, 3f, "0.00", " м",
                b => b.CornerRoundingOffset, (ref GroupMovementBalanceData b, float v) => b.CornerRoundingOffset = v);

            // ==================== Tab 4: Окружение ====================
            _windowView.CreateSectionHeader(4, "ОСНОВНЫЕ: ТУРНИКЕТЫ (СКОРОСТЬ КАЖДОГО)", true);
            AddEnvironmentSlider(4, "Турникет: Загон (СВ)", -180f, 180f, "0", "°/с",
                b => b.TurnstileRotationSpeedDegPerSec, (ref EnvironmentBalanceData b, float v) => b.TurnstileRotationSpeedDegPerSec = v, true);
            AddEnvironmentSlider(4, "Турникет: Поле 1 (Запад)", -180f, 180f, "0", "°/с",
                b => b.OpenTurnstile1SpeedDegPerSec, (ref EnvironmentBalanceData b, float v) => b.OpenTurnstile1SpeedDegPerSec = v, true);
            AddEnvironmentSlider(4, "Турникет: Поле 2 (Восток)", -180f, 180f, "0", "°/с",
                b => b.OpenTurnstile2SpeedDegPerSec, (ref EnvironmentBalanceData b, float v) => b.OpenTurnstile2SpeedDegPerSec = v, true);
            AddEnvironmentSlider(4, "Турникет: Поле 3 (Юг-Восток)", -180f, 180f, "0", "°/с",
                b => b.OpenTurnstile3SpeedDegPerSec, (ref EnvironmentBalanceData b, float v) => b.OpenTurnstile3SpeedDegPerSec = v, true);

            _windowView.CreateSectionHeader(4, "ОСНОВНЫЕ: КАТАЮЩИЕСЯ БЛОКИ", true);
            AddEnvironmentSlider(4, "Скорость движ. блоков", 0f, 3f, "0.00", "x",
                b => b.MovingObstacleSpeedMultiplier, (ref EnvironmentBalanceData b, float v) => b.MovingObstacleSpeedMultiplier = v, true);

            // ==================== Tab 5: Кровь и VFX ====================
            _windowView.CreateSectionHeader(5, "ОСНОВНЫЕ: МАСШТАБ КРОВИ И ШЛЕЙФ", true);
            AddVfxSlider(5, "Размер луж крови", 0.5f, 5.0f, "0.00", " м",
                b => b.BloodPuddleScale, (ref PackVfxBalanceData b, float v) => b.BloodPuddleScale = v, true);
            AddVfxSlider(5, "Лужа под трупом волка", 1.0f, 8.0f, "0.00", " м",
                b => b.DeathPoolScale, (ref PackVfxBalanceData b, float v) => b.DeathPoolScale = v, true);
            AddVfxSlider(5, "Интенсивность брызг", 0.2f, 3.0f, "0.00", "x",
                b => b.BurstIntensityMultiplier, (ref PackVfxBalanceData b, float v) => b.BurstIntensityMultiplier = v, true);
            AddVfxSlider(5, "Размазывание блоками (сила)", 0f, 2.0f, "0.00", "x",
                b => b.ObstacleSmearStrength, (ref PackVfxBalanceData b, float v) => b.ObstacleSmearStrength = v, true);
            AddVfxSlider(5, "Лимит активных луж", 60f, 600f, "0", "",
                b => b.MaxActiveGroundDecals, (ref PackVfxBalanceData b, float v) => b.MaxActiveGroundDecals = Mathf.RoundToInt(v), true);

            _windowView.CreateSectionHeader(5, "ТОНКИЕ: ЧАСТИЦЫ, ЦВЕТ И ВРЕМЯ ЖИЗНИ", false);
            AddVfxSlider(5, "Растекание лужи трупа", 1.0f, 15.0f, "0.0", " с",
                b => b.DeathPoolSpreadSeconds, (ref PackVfxBalanceData b, float v) => b.DeathPoolSpreadSeconds = v);
            AddVfxSlider(5, "Размер ошмётков еды", 0.4f, 4.0f, "0.00", " м",
                b => b.FoodStainScale, (ref PackVfxBalanceData b, float v) => b.FoodStainScale = v);
            AddVfxSlider(5, "Сила разлёта брызг", 0.3f, 3.0f, "0.00", "x",
                b => b.SprayForceMultiplier, (ref PackVfxBalanceData b, float v) => b.SprayForceMultiplier = v);
            AddVfxSlider(5, "Угол разлёта во все стороны", 15f, 90f, "0", "°",
                b => b.SpraySpreadAngle, (ref PackVfxBalanceData b, float v) => b.SpraySpreadAngle = v);
            AddVfxSlider(5, "Размер 3D-хлопьев", 0.4f, 3.0f, "0.00", "x",
                b => b.ChunkSizeMultiplier, (ref PackVfxBalanceData b, float v) => b.ChunkSizeMultiplier = v);
            AddVfxSlider(5, "Время хлопьев на земле", 1.5f, 30f, "0.0", " с",
                b => b.ChunkGroundLifetimeSeconds, (ref PackVfxBalanceData b, float v) => b.ChunkGroundLifetimeSeconds = v);
            AddVfxSlider(5, "Плотность пятен на удар", 0.2f, 3.0f, "0.00", "x",
                b => b.StainDensityMultiplier, (ref PackVfxBalanceData b, float v) => b.StainDensityMultiplier = v);
            AddVfxSlider(5, "Радиус разброса пятен", 0.3f, 4.0f, "0.00", " м",
                b => b.StainScatterRadius, (ref PackVfxBalanceData b, float v) => b.StainScatterRadius = v);
            AddVfxSlider(5, "Глубина цвета крови", 0.2f, 1.0f, "0.00", "",
                b => b.BloodColorDepth, (ref PackVfxBalanceData b, float v) => b.BloodColorDepth = v);
            AddVfxSlider(5, "Непрозрачность луж", 0.2f, 1.0f, "0.00", "",
                b => b.StainOpacity, (ref PackVfxBalanceData b, float v) => b.StainOpacity = v);
            AddVfxSlider(5, "Время жизни луж на карте", 10f, 600f, "0", " с",
                b => b.StainLifetimeSeconds, (ref PackVfxBalanceData b, float v) => b.StainLifetimeSeconds = v);
            AddVfxSlider(5, "Длина шлейфа размазывания", 1f, 18f, "0.0", " м",
                b => b.ObstacleSmearDistanceMeters, (ref PackVfxBalanceData b, float v) => b.ObstacleSmearDistanceMeters = v);
            AddVfxSlider(5, "Размер мазка размазывания", 0.5f, 4.0f, "0.00", " м",
                b => b.ObstacleSmearScale, (ref PackVfxBalanceData b, float v) => b.ObstacleSmearScale = v);
            AddVfxSlider(5, "Шаг штамповки шлейфа", 0.25f, 2.0f, "0.00", " м",
                b => b.ObstacleSmearStepSpacing, (ref PackVfxBalanceData b, float v) => b.ObstacleSmearStepSpacing = v);

            _windowView.CreateSectionHeader(5, "ШЕЙДЕРЫ ВОЛКОВ И GPU LOD (ФАЗА 2.1)", true);
            AddVfxSlider(5, "Стиль (0:АвтШк 1:АвтСт 2:Шк 3:Ст 4:Ориг)", 0f, 4f, "0", "",
                b => b.WolfShaderStyleIndex, (ref PackVfxBalanceData b, float v) => b.WolfShaderStyleIndex = Mathf.RoundToInt(v), true);
            AddVfxSlider(5, "Дистанция 32-слойн. меха (LOD0)", 0f, 32f, "0.0", " м",
                b => b.WolfFurLodDistanceMeters, (ref PackVfxBalanceData b, float v) => b.WolfFurLodDistanceMeters = v, true);
            AddVfxSlider(5, "Лимит волков в 32-слойн. мехе", 0f, 40f, "0", " шт",
                b => b.WolfMaxHeroFurCount, (ref PackVfxBalanceData b, float v) => b.WolfMaxHeroFurCount = Mathf.RoundToInt(v), true);
            AddVfxSlider(5, "Дистанция скрытия глаз (Eye LOD)", 8f, 45f, "0.0", " м",
                b => b.WolfEyeCullDistanceMeters, (ref PackVfxBalanceData b, float v) => b.WolfEyeCullDistanceMeters = v);
            AddVfxSlider(5, "Иней/снег на шерсти стаи", 0f, 1f, "0.00", "",
                b => b.WolfFrostAmount, (ref PackVfxBalanceData b, float v) => b.WolfFrostAmount = v);
        }

        private delegate void WolfMutator(ref WolfBalanceData data, float value);
        private delegate void SteeringMutator(ref CrowdSteeringBalanceData data, float value);
        private delegate void GroupMutator(ref GroupMovementBalanceData data, float value);
        private delegate void EnvironmentMutator(ref EnvironmentBalanceData data, float value);
        private delegate void VfxMutator(ref PackVfxBalanceData data, float value);
        private delegate void WorldTargetsMutator(ref WorldTargetsBalanceData data, float value);

        private void AddWolfSlider(
            int tabIndex,
            string label,
            float min,
            float max,
            string format,
            string suffix,
            Func<WolfBalanceData, float> getter,
            WolfMutator mutator,
            bool isPrimary = false)
        {
            RuntimeBalanceSliderRowView rowView = _windowView.CreateSliderRow(tabIndex);
            float initial = getter(_balanceService.Wolf);
            rowView.Configure(label, min, max, initial, format, suffix, isPrimary);

            Action<float> handler = value =>
            {
                WolfBalanceData copy = _balanceService.Wolf;
                mutator(ref copy, value);
                _balanceService.UpdateWolfBalance(in copy);
                _windowView.SetStatusMessage("Изменено в реальном времени (не сохранено в SO)", WarningColor);
            };

            rowView.OnValueChanged += handler;
            _rows.Add(new BoundSliderRow(rowView, handler, svc => getter(svc.Wolf)));
        }

        private void AddSteeringSlider(
            int tabIndex,
            string label,
            float min,
            float max,
            string format,
            string suffix,
            Func<CrowdSteeringBalanceData, float> getter,
            SteeringMutator mutator,
            bool isPrimary = false)
        {
            RuntimeBalanceSliderRowView rowView = _windowView.CreateSliderRow(tabIndex);
            float initial = getter(_balanceService.Steering);
            rowView.Configure(label, min, max, initial, format, suffix, isPrimary);

            Action<float> handler = value =>
            {
                CrowdSteeringBalanceData copy = _balanceService.Steering;
                mutator(ref copy, value);
                _balanceService.UpdateSteeringBalance(in copy);
                _windowView.SetStatusMessage("Изменено в реальном времени (не сохранено в SO)", WarningColor);
            };

            rowView.OnValueChanged += handler;
            _rows.Add(new BoundSliderRow(rowView, handler, svc => getter(svc.Steering)));
        }

        private void AddGroupSlider(
            int tabIndex,
            string label,
            float min,
            float max,
            string format,
            string suffix,
            Func<GroupMovementBalanceData, float> getter,
            GroupMutator mutator,
            bool isPrimary = false)
        {
            RuntimeBalanceSliderRowView rowView = _windowView.CreateSliderRow(tabIndex);
            float initial = getter(_balanceService.Group);
            rowView.Configure(label, min, max, initial, format, suffix, isPrimary);

            Action<float> handler = value =>
            {
                GroupMovementBalanceData copy = _balanceService.Group;
                mutator(ref copy, value);
                _balanceService.UpdateGroupBalance(in copy);
                _windowView.SetStatusMessage("Изменено в реальном времени (не сохранено в SO)", WarningColor);
            };

            rowView.OnValueChanged += handler;
            _rows.Add(new BoundSliderRow(rowView, handler, svc => getter(svc.Group)));
        }

        private void AddEnvironmentSlider(
            int tabIndex,
            string label,
            float min,
            float max,
            string format,
            string suffix,
            Func<EnvironmentBalanceData, float> getter,
            EnvironmentMutator mutator,
            bool isPrimary = false)
        {
            RuntimeBalanceSliderRowView rowView = _windowView.CreateSliderRow(tabIndex);
            float initial = getter(_balanceService.Environment);
            rowView.Configure(label, min, max, initial, format, suffix, isPrimary);

            Action<float> handler = value =>
            {
                EnvironmentBalanceData copy = _balanceService.Environment;
                mutator(ref copy, value);
                _balanceService.UpdateEnvironmentBalance(in copy);
                _windowView.SetStatusMessage("Изменено в реальном времени (не сохранено в SO)", WarningColor);
            };

            rowView.OnValueChanged += handler;
            _rows.Add(new BoundSliderRow(rowView, handler, svc => getter(svc.Environment)));
        }

        private void AddVfxSlider(
            int tabIndex,
            string label,
            float min,
            float max,
            string format,
            string suffix,
            Func<PackVfxBalanceData, float> getter,
            VfxMutator mutator,
            bool isPrimary = false)
        {
            RuntimeBalanceSliderRowView rowView = _windowView.CreateSliderRow(tabIndex);
            float initial = getter(_balanceService.Vfx);
            rowView.Configure(label, min, max, initial, format, suffix, isPrimary);

            Action<float> handler = value =>
            {
                PackVfxBalanceData copy = _balanceService.Vfx;
                mutator(ref copy, value);
                _balanceService.UpdateVfxBalance(in copy);
                _windowView.SetStatusMessage("Изменено в реальном времени (не сохранено в SO)", WarningColor);
            };

            rowView.OnValueChanged += handler;
            _rows.Add(new BoundSliderRow(rowView, handler, svc => getter(svc.Vfx)));
        }

        private void AddWorldTargetsSlider(
            int tabIndex,
            string label,
            float min,
            float max,
            string format,
            string suffix,
            Func<WorldTargetsBalanceData, float> getter,
            WorldTargetsMutator mutator,
            bool isPrimary = false)
        {
            RuntimeBalanceSliderRowView rowView = _windowView.CreateSliderRow(tabIndex);
            float initial = getter(_balanceService.WorldTargets);
            rowView.Configure(label, min, max, initial, format, suffix, isPrimary);

            Action<float> handler = value =>
            {
                WorldTargetsBalanceData copy = _balanceService.WorldTargets;
                mutator(ref copy, value);
                _balanceService.UpdateWorldTargetsBalance(in copy);
                _windowView.SetStatusMessage("Изменено в реальном времени (не сохранено в SO)", WarningColor);
            };

            rowView.OnValueChanged += handler;
            _rows.Add(new BoundSliderRow(rowView, handler, svc => getter(svc.WorldTargets)));
        }

        private readonly struct BoundSliderRow
        {
            private readonly RuntimeBalanceSliderRowView _view;
            private readonly Action<float> _handler;
            private readonly Func<RuntimeBalanceService, float> _getter;

            public BoundSliderRow(
                RuntimeBalanceSliderRowView view,
                Action<float> handler,
                Func<RuntimeBalanceService, float> getter)
            {
                _view = view;
                _handler = handler;
                _getter = getter;
            }

            public void SyncFromService(RuntimeBalanceService service)
            {
                if (_view != null)
                {
                    _view.SetValueWithoutNotify(_getter(service));
                }
            }

            public void Dispose()
            {
                if (_view != null)
                {
                    _view.OnValueChanged -= _handler;
                }
            }
        }
    }
}
