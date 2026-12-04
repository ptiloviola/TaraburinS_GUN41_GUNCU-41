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

        public override void InstallBindings()
        {
            if (_controlHudView == null)
            {
                throw new InvalidOperationException($"{nameof(HudInstaller)} requires {nameof(ControlHudView)}.");
            }

            if (_selectionBoxView == null)
            {
                throw new InvalidOperationException($"{nameof(HudInstaller)} requires {nameof(SelectionBoxView)}.");
            }

            if (_contextTooltipView == null)
            {
                throw new InvalidOperationException($"{nameof(HudInstaller)} requires {nameof(ContextTooltipView)}.");
            }

            Container.Bind<ControlHudView>().FromInstance(_controlHudView).AsSingle();
            Container.Bind<SelectionBoxView>().FromInstance(_selectionBoxView).AsSingle();
            Container.Bind<ContextTooltipView>().FromInstance(_contextTooltipView).AsSingle();
            Container.BindInterfacesTo<ControlHudPresenter>().AsSingle();
        }
    }
}
