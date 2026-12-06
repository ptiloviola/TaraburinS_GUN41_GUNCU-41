using System;
using UnityEngine;
using WolfPack.Infrastructure.Pooling;

namespace WolfPack.Units.Vfx
{
    public sealed class ChunkBurstVfxView : MonoBehaviour, IPoolableEntity
    {
        [SerializeField] private ParticleSystem _chunksSystem;
        [SerializeField] private ParticleSystem _dropletsSystem;

        private Action<ChunkBurstVfxView> _onCompleted;
        private float _remainingLifetime;
        private bool _isPlaying;
        private bool _baseCached;

        private ParticleSystem.MinMaxCurve _baseChunkSpeed;
        private ParticleSystem.MinMaxCurve _baseChunkSizeX;
        private ParticleSystem.MinMaxCurve _baseChunkSizeY;
        private ParticleSystem.MinMaxCurve _baseChunkSizeZ;

        private ParticleSystem.MinMaxCurve _baseDropSpeed;
        private ParticleSystem.MinMaxCurve _baseDropSizeX;
        private ParticleSystem.MinMaxCurve _baseDropSizeY;
        private ParticleSystem.MinMaxCurve _baseDropSizeZ;

        private void Awake()
        {
            CacheBaseCurves();
        }

        public void Play(
            Color primaryColor,
            Color secondaryColor,
            Vector3 sprayDirection,
            int chunkCount,
            int dropletCount,
            float sprayForceScale,
            float spreadAngleDeg,
            float chunkSizeScale,
            float groundLifetimeSeconds,
            Action<ChunkBurstVfxView> onCompleted)
        {
            CacheBaseCurves();
            _onCompleted = onCompleted;

            Vector3 dir = sprayDirection;
            dir.y = Mathf.Max(0.55f, dir.y);
            if (dir.sqrMagnitude > 0.001f)
            {
                transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
            }

            ParticleSystem.MinMaxGradient gradient = new ParticleSystem.MinMaxGradient(primaryColor, secondaryColor)
            {
                mode = ParticleSystemGradientMode.TwoColors
            };

            float safeForce = Mathf.Clamp(sprayForceScale, 0.3f, 3.5f);
            float safeAngle = Mathf.Clamp(spreadAngleDeg, 12f, 90f);
            float safeSize = Mathf.Clamp(chunkSizeScale, 0.35f, 3.5f);
            float safeLife = Mathf.Clamp(groundLifetimeSeconds, 1.2f, 35f);

            EmitLayer(
                _chunksSystem,
                gradient,
                chunkCount,
                _baseChunkSpeed,
                _baseChunkSizeX,
                _baseChunkSizeY,
                _baseChunkSizeZ,
                safeForce,
                safeAngle,
                safeSize,
                safeLife * 0.78f,
                safeLife * 1.15f);

            EmitLayer(
                _dropletsSystem,
                gradient,
                dropletCount,
                _baseDropSpeed,
                _baseDropSizeX,
                _baseDropSizeY,
                _baseDropSizeZ,
                safeForce * 1.20f,
                Mathf.Min(90f, safeAngle * 1.15f),
                safeSize * 0.95f,
                safeLife * 0.60f,
                safeLife * 0.95f);

            _remainingLifetime = safeLife * 1.20f + 0.6f;
            _isPlaying = true;
        }

        public void OnSpawned()
        {
            _isPlaying = false;
            _remainingLifetime = 0f;
            _onCompleted = null;
        }

        public void OnDespawned()
        {
            _isPlaying = false;
            _remainingLifetime = 0f;
            _onCompleted = null;

            if (_chunksSystem != null) _chunksSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (_dropletsSystem != null) _dropletsSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        // Centralized tick invoked by PackVfxService.Tick() (zero per-burst Update overhead)
        public bool TickBurst(float deltaTime)
        {
            if (!_isPlaying)
            {
                return false;
            }

            _remainingLifetime -= deltaTime;
            if (_remainingLifetime <= 0f)
            {
                _isPlaying = false;
                Action<ChunkBurstVfxView> callback = _onCompleted;
                _onCompleted = null;
                callback?.Invoke(this);
                return false;
            }

            return true;
        }

        private void CacheBaseCurves()
        {
            if (_baseCached)
            {
                return;
            }

            _baseCached = true;
            if (_chunksSystem != null)
            {
                ParticleSystem.MainModule m = _chunksSystem.main;
                _baseChunkSpeed = m.startSpeed;
                _baseChunkSizeX = m.startSizeX;
                _baseChunkSizeY = m.startSizeY;
                _baseChunkSizeZ = m.startSizeZ;
            }

            if (_dropletsSystem != null)
            {
                ParticleSystem.MainModule m = _dropletsSystem.main;
                _baseDropSpeed = m.startSpeed;
                _baseDropSizeX = m.startSizeX;
                _baseDropSizeY = m.startSizeY;
                _baseDropSizeZ = m.startSizeZ;
            }
        }

        private static void EmitLayer(
            ParticleSystem ps,
            ParticleSystem.MinMaxGradient colorGradient,
            int count,
            ParticleSystem.MinMaxCurve baseSpeed,
            ParticleSystem.MinMaxCurve baseSizeX,
            ParticleSystem.MinMaxCurve baseSizeY,
            ParticleSystem.MinMaxCurve baseSizeZ,
            float speedScale,
            float spreadAngleDeg,
            float sizeScale,
            float minLife,
            float maxLife)
        {
            if (ps == null || count <= 0)
            {
                return;
            }

            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = ps.main;
            main.startColor = colorGradient;
            main.simulationSpeed = 1f;
            main.maxParticles = Mathf.Max(128, count + 16);
            main.startLifetime = new ParticleSystem.MinMaxCurve(minLife, maxLife);
            main.startSpeed = ScaleCurve(baseSpeed, speedScale);
            main.startSizeX = ScaleCurve(baseSizeX, sizeScale);
            main.startSizeY = ScaleCurve(baseSizeY, sizeScale);
            main.startSizeZ = ScaleCurve(baseSizeZ, sizeScale);

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.angle = spreadAngleDeg;

            ps.Emit(count);
        }

        private static ParticleSystem.MinMaxCurve ScaleCurve(ParticleSystem.MinMaxCurve curve, float scale)
        {
            return new ParticleSystem.MinMaxCurve(curve.constantMin * scale, curve.constantMax * scale);
        }
    }
}
