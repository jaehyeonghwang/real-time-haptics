using System;
using TMPro;
using UnityEngine;

namespace ZombieGame
{
    [Serializable]
    public class ZBank
    {
        public string name;
        public AudioClip[] clips;
        [Range(0f, 1.5f)] public float volume = 1f;
    }

    /// <summary>Everything the game creates while it runs: prefabs, meshes, materials, sounds. Filled by the builder.</summary>
    public class ZLibrary : ScriptableObject
    {
        [Header("Zombies (one of the variants is picked)")]
        public ZZombie[] normal;
        public ZZombie[] kid, pumpkin, big;
        public GameObject ghost;

        [Header("Materials")]
        public Material toy;
        public Material ghostly, additive, blend, text, textOver;
        public Shader lens;
        public Texture2D palette;

        [Header("Effect meshes")]
        public Mesh puff;
        public Mesh star, heart, cube, splinter, dart, casing, petal;

        [Header("Effect pictures")]
        public Texture2D glow;
        public Texture2D ring, burst, white;

        public TMP_FontAsset font;
        public ZBank[] sounds;

        public ZZombie[] Variants(ZombieKind k) => k switch
        {
            ZombieKind.Kid => kid,
            ZombieKind.Pumpkin => pumpkin,
            ZombieKind.Big => big,
            _ => normal,
        };
    }
}
