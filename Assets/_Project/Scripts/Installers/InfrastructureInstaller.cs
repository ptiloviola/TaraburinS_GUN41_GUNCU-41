using System;
using UnityEngine;
using WolfPack.Input;
using Zenject;

namespace WolfPack.Installers
{
    public sealed class InfrastructureInstaller : MonoInstaller
    {
        [SerializeField] private Camera _sceneCamera;

        public override void InstallBindings()
        {
            if (_sceneCamera == null)
            {
                throw new InvalidOperationException($"{nameof(InfrastructureInstaller)} requires a Scene Camera reference.");
            }

            Container.Bind<Camera>().FromInstance(_sceneCamera).AsSingle();
            Container.BindInterfacesTo<StandaloneInputService>().AsSingle();
        }
    }
}
