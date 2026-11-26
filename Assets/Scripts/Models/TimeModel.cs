using System;
using System.Threading;
using Core.Utils;
using Cysharp.Threading.Tasks;
using Models.Interfaces;
using UniRx;

namespace Models
{
    public sealed class TimeModel : ITimeModel
    {
        private readonly ReactiveProperty<int> _gameTime = new();
        private readonly CancellationTokenSource _cancellationTokenSource = new();

        public IObservable<int> GameTime => _gameTime;

        public void Initialize() => CountTime(_cancellationTokenSource.Token).Forget();

        private async UniTask CountTime(CancellationToken cancellationToken)
        {
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    await UniTask.Delay(NumericConstants.One * 1000, cancellationToken: cancellationToken);
                    _gameTime.Value++;
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        public void Dispose()
        {
            if (!_cancellationTokenSource.IsCancellationRequested)
            {
                _cancellationTokenSource.Cancel();
            }

            _cancellationTokenSource.Dispose();
        }
    }
}