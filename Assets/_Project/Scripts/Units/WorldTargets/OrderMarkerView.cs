using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using WolfPack.Infrastructure.Pooling;

namespace WolfPack.Units.WorldTargets
{
    public sealed class OrderMarkerView : MonoBehaviour, IPoolableEntity
    {
        [SerializeField] private float _lifetimeSeconds = 0.85f;
        [SerializeField] private float _maxScale = 1.6f;

        private CancellationTokenSource _lifetimeCts;
        private Action<OrderMarkerView> _returnToPoolCallback;

        public void Initialize(Action<OrderMarkerView> returnToPoolCallback)
        {
            _returnToPoolCallback = returnToPoolCallback ?? throw new ArgumentNullException(nameof(returnToPoolCallback));
        }

        public void OnSpawned()
        {
            CancelLifetime();
            transform.localScale = Vector3.one * 0.4f;
            _lifetimeCts = new CancellationTokenSource();
            RunLifetimeAsync(_lifetimeCts.Token).Forget();
        }

        public void OnDespawned()
        {
            CancelLifetime();
        }

        private void OnDestroy()
        {
            CancelLifetime();
        }

        private async UniTaskVoid RunLifetimeAsync(CancellationToken ct)
        {
            try
            {
                float elapsed = 0f;
                while (elapsed < _lifetimeSeconds)
                {
                    ct.ThrowIfCancellationRequested();
                    elapsed += Time.deltaTime;
                    float t = Mathf.Clamp01(elapsed / _lifetimeSeconds);
                    float scale = Mathf.Lerp(0.4f, _maxScale, t);
                    transform.localScale = new Vector3(scale, 0.05f, scale);
                    await UniTask.Yield(PlayerLoopTiming.Update, ct);
                }

                _returnToPoolCallback?.Invoke(this);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        private void CancelLifetime()
        {
            if (_lifetimeCts != null)
            {
                _lifetimeCts.Cancel();
                _lifetimeCts.Dispose();
                _lifetimeCts = null;
            }
        }
    }
}
