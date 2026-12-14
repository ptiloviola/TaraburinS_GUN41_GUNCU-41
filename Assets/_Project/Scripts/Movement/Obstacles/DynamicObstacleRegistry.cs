using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.Movement
{
    public sealed class DynamicObstacleRegistry
    {
        private readonly List<MovingObstacle> _movingObstacles = new List<MovingObstacle>(16);
        private readonly List<RotatingTurnstile> _turnstiles = new List<RotatingTurnstile>(8);

        public IReadOnlyList<MovingObstacle> MovingObstacles => _movingObstacles;
        public IReadOnlyList<RotatingTurnstile> Turnstiles => _turnstiles;

        public void Register(MovingObstacle obstacle)
        {
            if (obstacle != null && !_movingObstacles.Contains(obstacle))
            {
                _movingObstacles.Add(obstacle);
            }
        }

        public void Unregister(MovingObstacle obstacle)
        {
            if (obstacle != null)
            {
                _movingObstacles.Remove(obstacle);
            }
        }

        public void Register(RotatingTurnstile turnstile)
        {
            if (turnstile != null && !_turnstiles.Contains(turnstile))
            {
                _turnstiles.Add(turnstile);
            }
        }

        public void Unregister(RotatingTurnstile turnstile)
        {
            if (turnstile != null)
            {
                _turnstiles.Remove(turnstile);
            }
        }
    }
}
