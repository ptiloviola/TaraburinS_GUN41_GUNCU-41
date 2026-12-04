using System;
using System.Collections.Generic;
using UnityEngine;
using Zenject;

namespace WolfPack.Infrastructure.Pooling
{
    public sealed class ComponentPool<T> where T : Component, IPoolableEntity
    {
        private readonly IInstantiator _instantiator;
        private readonly T _prefab;
        private readonly Transform _container;
        private readonly Stack<T> _inactive = new Stack<T>();
        private readonly HashSet<T> _active = new HashSet<T>();

        public int ActiveCount => _active.Count;
        public int PooledCount => _inactive.Count;
        public int TotalCount => _active.Count + _inactive.Count;

        public ComponentPool(IInstantiator instantiator, T prefab, Transform container)
        {
            _instantiator = instantiator ?? throw new ArgumentNullException(nameof(instantiator));
            _prefab = prefab != null ? prefab : throw new ArgumentNullException(nameof(prefab));
            _container = container != null ? container : throw new ArgumentNullException(nameof(container));
        }

        public void Prewarm(int count)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), "Prewarm count cannot be negative.");
            }

            for (int i = 0; i < count; i++)
            {
                T instance = CreateInstance();
                instance.gameObject.SetActive(false);
                _inactive.Push(instance);
            }
        }

        public T Spawn(Vector3 position, Quaternion rotation)
        {
            T instance = _inactive.Count > 0 ? _inactive.Pop() : CreateInstance();

            Transform instanceTransform = instance.transform;
            instanceTransform.SetPositionAndRotation(position, rotation);
            instance.gameObject.SetActive(true);

            _active.Add(instance);
            instance.OnSpawned();
            return instance;
        }

        public void Despawn(T instance)
        {
            if (instance == null)
            {
                throw new ArgumentNullException(nameof(instance));
            }

            if (!_active.Remove(instance))
            {
                throw new InvalidOperationException(
                    $"Attempted to despawn '{instance.name}' which is not tracked as active in {nameof(ComponentPool<T>)}.");
            }

            instance.OnDespawned();
            instance.gameObject.SetActive(false);
            instance.transform.SetParent(_container, false);
            _inactive.Push(instance);
        }

        private T CreateInstance()
        {
            T instance = _instantiator.InstantiatePrefabForComponent<T>(_prefab, _container);
            if (instance == null)
            {
                throw new InvalidOperationException(
                    $"Failed to instantiate component '{typeof(T).Name}' from prefab '{_prefab.name}'.");
            }

            return instance;
        }
    }
}
