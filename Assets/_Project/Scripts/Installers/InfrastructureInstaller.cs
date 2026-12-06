using System;
using UnityEngine;
using WolfPack.Infrastructure.Telemetry;
using WolfPack.Input;
using Zenject;

namespace WolfPack.Installers
{
    public sealed class InfrastructureInstaller : MonoInstaller
    {
        [SerializeField] private Camera _sceneCamera;
        [SerializeField] private RtsCameraSettings _cameraSettings;
        [SerializeField] private InputSettings _inputSettings;

        public override void InstallBindings()
        {
            if (_sceneCamera == null) throw new InvalidOperationException($"{nameof(InfrastructureInstaller)} requires a Scene Camera reference.");
            if (_cameraSettings == null) throw new InvalidOperationException($"{nameof(InfrastructureInstaller)} requires {nameof(RtsCameraSettings)}.");
            if (_inputSettings == null) throw new InvalidOperationException($"{nameof(InfrastructureInstaller)} requires {nameof(InputSettings)}.");

            Container.Bind<Camera>().FromInstance(_sceneCamera).AsSingle();
            Container.Bind<RtsCameraSettings>().FromInstance(_cameraSettings).AsSingle();
            Container.Bind<InputSettings>().FromInstance(_inputSettings).AsSingle();
            Container.BindInterfacesTo<StandaloneInputService>().AsSingle();
            Container.BindInterfacesAndSelfTo<PerformanceTelemetryService>().AsSingle();
        }
    }
}
