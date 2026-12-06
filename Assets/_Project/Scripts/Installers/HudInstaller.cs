using System;
using UnityEngine;
using WolfPack.UI.Presenters;
using WolfPack.UI.Views;
using Zenject;

namespace WolfPack.Installers
{
    public sealed class HudInstaller : MonoInstaller
    {
        [SerializeField] private ControlHudView _controlHudView;
        [SerializeField] private SelectionBoxView _selectionBoxView;
        [SerializeField] private ContextTooltipView _contextTooltipView;
        [SerializeField] private FormationPreviewView _formationPreviewView;
        [SerializeField] private OrderQueueLineView _orderQueueLineView;
        [SerializeField] private RuntimeBalanceWindowView _runtimeBalanceWindowView;
        [SerializeField] private PerformanceOverlayView _performanceOverlayView;

        public override void InstallBindings()
        {
            if (_controlHudView == null) throw new InvalidOperationException($"{nameof(HudInstaller)} requires {nameof(ControlHudView)}.");
            if (_selectionBoxView == null) throw new InvalidOperationException($"{nameof(HudInstaller)} requires {nameof(SelectionBoxView)}.");
            if (_contextTooltipView == null) throw new InvalidOperationException($"{nameof(HudInstaller)} requires {nameof(ContextTooltipView)}.");
            if (_formationPreviewView == null) throw new InvalidOperationException($"{nameof(HudInstaller)} requires {nameof(FormationPreviewView)}.");
            if (_orderQueueLineView == null) throw new InvalidOperationException($"{nameof(HudInstaller)} requires {nameof(OrderQueueLineView)}.");
            if (_runtimeBalanceWindowView == null) throw new InvalidOperationException($"{nameof(HudInstaller)} requires {nameof(RuntimeBalanceWindowView)}.");
            if (_performanceOverlayView == null) throw new InvalidOperationException($"{nameof(HudInstaller)} requires {nameof(PerformanceOverlayView)}.");

            Container.Bind<ControlHudView>().FromInstance(_controlHudView).AsSingle();
            Container.Bind<SelectionBoxView>().FromInstance(_selectionBoxView).AsSingle();
            Container.Bind<ContextTooltipView>().FromInstance(_contextTooltipView).AsSingle();
            Container.Bind<FormationPreviewView>().FromInstance(_formationPreviewView).AsSingle();
            Container.Bind<OrderQueueLineView>().FromInstance(_orderQueueLineView).AsSingle();
            Container.Bind<RuntimeBalanceWindowView>().FromInstance(_runtimeBalanceWindowView).AsSingle();
            Container.Bind<PerformanceOverlayView>().FromInstance(_performanceOverlayView).AsSingle();
            Container.BindInterfacesTo<ControlHudPresenter>().AsSingle();
            Container.BindInterfacesTo<RuntimeBalanceWindowPresenter>().AsSingle();
            Container.BindInterfacesTo<PerformanceOverlayPresenter>().AsSingle();
        }
    }
}
