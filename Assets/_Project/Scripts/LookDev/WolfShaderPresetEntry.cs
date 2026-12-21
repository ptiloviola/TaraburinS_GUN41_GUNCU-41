using System;
using UnityEngine;

namespace WolfPack.LookDev
{
    [Serializable]
    public struct WolfShaderPresetEntry
    {
        public string DisplayName;
        public string PassBadge;
        public Material BodyMaterial;
        public bool UseCustomEyeMaterial;
        public bool SupportsDynamicParams;
    }
}
