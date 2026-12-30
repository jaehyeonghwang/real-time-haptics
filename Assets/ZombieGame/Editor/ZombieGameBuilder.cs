using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;

namespace ZombieGame.EditorTools
{
    /// <summary>
    /// Builds the zombie game from the free packs in ThirdParty and from code: colours, toy meshes, guns, zombies, the
    /// floating graveyard and the scene. The result is saved, so the game runs without ever calling this.
    /// </summary>
    public static partial class ZombieGameBuilder
    {
        public const string Root = "Assets/ZombieGame", Gen = Root + "/Generated", ScenePath = Root + "/ZombieGame.unity";
        const string Grave = Root + "/ThirdParty/Kenney/GraveyardKit/", Blaster = Root + "/ThirdParty/Kenney/BlasterKit/";
        const string Particle = Root + "/ThirdParty/Kenney/ParticlePack/", Sounds = Root + "/ThirdParty/Kenney/Sounds/", Own = Root + "/Audio/";
        const string RigPrefab = "Assets/Samples/XR Interaction Toolkit/3.5.0/Starter Assets/Prefabs/XR Origin (XR Rig).prefab";

        static Material _toy, _world, _ghostly, _cloud, _shiny, _additive, _blend, _over, _sky, _text, _textThin;
        static TMP_FontAsset _font;
        static ZLibrary _lib;
        static string _meshFile;
        static readonly Dictionary<string, Mesh> Cache = new Dictionary<string, Mesh>();

        [MenuItem("HapticLens/Zombie Game/Open Scene", false, 60)]
        public static void Open()
        {
            if (!File.Exists(ScenePath)) { Build(); return; }
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(ScenePath);
        }

        [MenuItem("HapticLens/Zombie Game/Build Scene", false, 61)]
        public static void Build()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            ImportSettings();
            if (AssetDatabase.IsValidFolder(Gen)) AssetDatabase.DeleteAsset(Gen);
            AssetDatabase.CreateFolder(Root, "Generated");
            Cache.Clear();
            _meshFile = null;
            Materials();
            Font();
            _lib = ScriptableObject.CreateInstance<ZLibrary>();
            AssetDatabase.CreateAsset(_lib, Gen + "/Library.asset");
            Library();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            BuildScene();
            EditorUtility.SetDirty(_lib);
            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(scene, ScenePath);
            var list = EditorBuildSettings.scenes.ToList();
            if (list.All(s => s.path != ScenePath)) { list.Add(new EditorBuildSettingsScene(ScenePath, true)); EditorBuildSettings.scenes = list.ToArray(); }
            AssetDatabase.SaveAssets();
            Debug.Log("[ZombieGame] Scene built: " + ScenePath);
        }

        public static void BuildBatch()
        {
            Build();
            EditorApplication.Exit(File.Exists(ScenePath) ? 0 : 1);
        }

        // ---- imports -------------------------------------------------------------------------------------------------------------------

        static void ImportSettings()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { Root + "/ThirdParty" }))
            {
                var m = (ModelImporter)AssetImporter.GetAtPath(AssetDatabase.GUIDToAssetPath(guid));
                if (m.isReadable && m.materialImportMode == ModelImporterMaterialImportMode.None && !m.importAnimation) continue;
                m.isReadable = true;
                m.materialImportMode = ModelImporterMaterialImportMode.None;
                m.importAnimation = false;
                m.animationType = ModelImporterAnimationType.None;
                m.importCameras = m.importLights = m.importBlendShapes = m.importVisibility = false;
                m.importTangents = ModelImporterTangents.None;
                m.SaveAndReimport();
            }
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Root }))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                if (!(AssetImporter.GetAtPath(p) is TextureImporter t)) continue;
                bool palette = p.Contains("palette") || p.Contains("colormap"), moon = p.Contains("moon");
                int size = palette || moon ? 512 : 256;
                var compression = palette ? TextureImporterCompression.Uncompressed : TextureImporterCompression.CompressedHQ;
                bool mips = !palette && !moon;
                if (t.wrapMode == TextureWrapMode.Clamp && t.maxTextureSize == size && t.textureCompression == compression && t.mipmapEnabled == mips) continue;
                t.wrapMode = TextureWrapMode.Clamp;
                t.maxTextureSize = size;
                t.textureCompression = compression;
                t.mipmapEnabled = mips;
                t.alphaIsTransparency = moon;
                t.SaveAndReimport();
            }
            foreach (var guid in AssetDatabase.FindAssets("t:AudioClip", new[] { Root }))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                var a = (AudioImporter)AssetImporter.GetAtPath(p);
                bool loop = p.Contains("waltz") || p.Contains("night");
                var s = a.defaultSampleSettings;
                var load = loop ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
                if (a.forceToMono && s.loadType == load) continue;
                a.forceToMono = true;
                s.loadType = load;
                s.quality = 0.7f;
                a.defaultSampleSettings = s;
                a.SaveAndReimport();
            }
        }

        static T Load<T>(string path) where T : Object
        {
            var o = AssetDatabase.LoadAssetAtPath<T>(path);
            if (o == null) Debug.LogError("[ZombieGame] Missing asset " + path);
            return o;
        }

        // ---- materials and font ------------------------------------------------------------------------------------------------------------

        static Material Mat(string name, string shader, System.Action<Material> set)
        {
            var m = new Material(Shader.Find(shader)) { name = name, enableInstancing = true };
            set?.Invoke(m);
            AssetDatabase.CreateAsset(m, $"{Gen}/{name}.mat");
            return m;
        }

        static void Materials()
        {
            var palette = Load<Texture2D>(Root + "/Art/zg_palette.png");
            _toy = Mat("Toy", "ZombieGame/Toy", m => m.mainTexture = palette);
            _world = Mat("Toy World", "ZombieGame/Toy", m => { m.mainTexture = palette; m.SetFloat("_RimStrength", 0.13f); m.SetFloat("_Glow", 1.1f); });
            _ghostly = Mat("Toy Ghost", "ZombieGame/Toy", m => { m.mainTexture = palette; m.SetFloat("_Self", 0.34f); m.SetFloat("_RimStrength", 0.7f); m.SetColor("_Color", new Color(0.66f, 0.80f, 1f)); });
            _cloud = Mat("Toy Cloud", "ZombieGame/Toy", m => { m.mainTexture = palette; m.SetFloat("_Self", 0.16f); m.SetFloat("_RimStrength", 0.30f); m.SetColor("_Color", new Color(0.62f, 0.58f, 0.88f)); });
            _shiny = Mat("Toy Glowing", "ZombieGame/Toy", m => { m.mainTexture = palette; m.SetFloat("_Self", 0.32f); });
            var white = Texture2D.whiteTexture;
            _additive = Mat("Fx Add", "ZombieGame/Fx", m => { m.SetFloat("_Src", 5); m.SetFloat("_Dst", 1); m.mainTexture = Load<Texture2D>(Particle + "circle_05.png"); });
            _blend = Mat("Fx Blend", "ZombieGame/Fx", m => { m.SetFloat("_Src", 5); m.SetFloat("_Dst", 10); });
            _over = Mat("Fx Vignette", "ZombieGame/Fx", m => { m.SetFloat("_Src", 5); m.SetFloat("_Dst", 10); m.SetFloat("_ZTestMode", 8); m.renderQueue = 3900; });
            _sky = Mat("Sky", "ZombieGame/Sky", m =>
            {
                m.SetTexture("_MoonTex", Load<Texture2D>(Root + "/Art/zg_moon.png"));
                m.SetVector("_MoonDir", Quaternion.Euler(-27f, -24f, 0f) * Vector3.forward);
            });
        }

        /// <summary>Every character the game writes, collected from its scripts.</summary>
        static string Characters()
        {
            var set = new SortedSet<char>();
            for (char c = ' '; c <= '~'; c++) set.Add(c);
                        foreach (var f in Directory.GetFiles(Root + "/Scripts", "*.cs").Concat(Directory.GetFiles(Root + "/Editor", "*.cs")))
                foreach (char c in File.ReadAllText(f)) if (c >= '\uAC00' && c < '\uD7A3') set.Add(c);
            // a few more, so that small changes of the texts do not need a rebuild
            foreach (char c in "가나다라마바사아자차카타파하거너더러머버서어저처커터퍼허고노도로모보소오조초코토포호구누두루무부수우주추쿠투푸후그느드르므브스으즈츠크트프흐기니디리미비시이지치키티피히게에세제네데레메베은는을를과와의명점수높음낮음왼오른쪽앞뒤위아래손눈귀발총알탄약장전준비시작끝다음이전설정소리음악크게작게") set.Add(c);
            var sb = new StringBuilder();
            foreach (char c in set) sb.Append(c);
            return sb.ToString();
        }

        static void Font()
        {
            var ttf = Load<Font>(Root + "/ThirdParty/Jua/Jua-Regular.ttf");
            _font = TMP_FontAsset.CreateFontAsset(ttf, 62, 6, GlyphRenderMode.SDFAA, 2048, 1024, AtlasPopulationMode.Dynamic, false);
            _font.name = "Jua SDF";
            _font.TryAddCharacters(Characters(), out string missing);
            _font.atlasPopulationMode = AtlasPopulationMode.Static;
            AssetDatabase.CreateAsset(_font, Gen + "/Jua SDF.asset");
            _font.material.name = "Jua SDF Material";
            var tex = _font.atlasTexture;
            tex.name = "Jua SDF Atlas";
            AssetDatabase.AddObjectToAsset(_font.material, _font);
            AssetDatabase.AddObjectToAsset(tex, _font);
            Material Outline(string name, float width, Color c)
            {
                var m = new Material(_font.material) { name = name };
                m.shader = Shader.Find("TextMeshPro/Distance Field");
                m.SetFloat(ShaderUtilities.ID_FaceDilate, width * 0.9f);
                m.SetFloat(ShaderUtilities.ID_OutlineWidth, width);
                m.SetColor(ShaderUtilities.ID_OutlineColor, c);
                AssetDatabase.CreateAsset(m, $"{Gen}/{name}.mat");
                return m;
            }
            _text = Outline("Text Bold", 0.22f, new Color(0.17f, 0.10f, 0.30f));
            _textThin = Outline("Text", 0.12f, new Color(0.20f, 0.12f, 0.28f));
            Debug.Log($"[ZombieGame] Font: {_font.characterTable.Count} characters, missing '{missing}'");
        }

        // ---- meshes ----------------------------------------------------------------------------------------------------------------------------

        static Mesh Keep(MeshBuf b, string name) => Keep(b.ToMesh(name));

        static Mesh Keep(Mesh m)
        {
            if (_meshFile == null) { _meshFile = Gen + "/Meshes.asset"; AssetDatabase.CreateAsset(m, _meshFile); }
            else AssetDatabase.AddObjectToAsset(m, _meshFile);
            return m;
        }

        /// <summary>A mesh of a model by the name of its node.</summary>
        static Mesh Model(string path, string node = null)
        {
            var go = Load<GameObject>(path);
            foreach (var f in go.GetComponentsInChildren<MeshFilter>(true)) if (node == null || f.name == node) return f.sharedMesh;
            Debug.LogError($"[ZombieGame] {path} has no part {node}");
            return null;
        }

        static GameObject Part(string name, Transform parent, Mesh mesh, Vector3 at = default, Quaternion? rot = null, Material mat = null, bool shadows = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            go.transform.localRotation = rot ?? Quaternion.identity;
            if (mesh != null)
            {
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = mat != null ? mat : _toy;
                r.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
                r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            }
            return go;
        }

        static Transform Empty(string name, Transform parent, Vector3 at = default)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = at;
            return t;
        }

        static TextMeshPro Text(string name, Transform parent, Vector3 at, float letter, Vector2 box, string s, TextAlignmentOptions align = TextAlignmentOptions.Center, Material mat = null, Color? color = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            var t = go.AddComponent<TextMeshPro>();
            t.font = _font;
            t.fontSharedMaterial = mat != null ? mat : _textThin;
            t.rectTransform.sizeDelta = box;
            t.fontSize = letter * 10f;      // about ten points per metre of letter height
            t.alignment = align;
            t.color = color ?? Color.white;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.text = s;
            return t;
        }

        // ---- the library ---------------------------------------------------------------------------------------------------------------------------

        static void Library()
        {
            _lib.toy = _toy; _lib.ghostly = _ghostly; _lib.additive = _additive; _lib.blend = _blend; _lib.text = _textThin; _lib.textOver = _text;
            _lib.lens = Load<Shader>(Root + "/Shaders/ZLens.shader");
            _lib.palette = Load<Texture2D>(Root + "/Art/zg_palette.png");
            _lib.font = _font;
            _lib.glow = Load<Texture2D>(Particle + "circle_05.png");
            _lib.ring = Load<Texture2D>(Particle + "circle_02.png");
            _lib.burst = Load<Texture2D>(Particle + "scorch_01.png");

            _lib.puff = Keep(new MeshBuf().Ball(Vector3.zero, Vector3.one * 0.5f, 1, Cell.Plain, 0.06f, 3), "Puff");
            _lib.star = Keep(new MeshBuf().Prism(ZMeshKit.Star(0.5f, 0.24f), 0.16f, Cell.Yellow, puff: 0.09f), "Star");
            _lib.heart = Keep(new MeshBuf().Prism(ZMeshKit.Heart(1f), 0.20f, Cell.Coral, puff: 0.12f), "Heart");
            _lib.cube = Keep(new MeshBuf().Box(Vector3.zero, Vector3.one, 0.18f, Cell.Plain), "Clod");
            _lib.splinter = Keep(new MeshBuf().Box(Vector3.zero, new Vector3(0.34f, 1f, 0.2f), 0.08f, Cell.Salmon), "Splinter");
            _lib.petal = Keep(new MeshBuf().Box(Vector3.zero, new Vector3(1f, 0.6f, 0.06f), 0.02f, Cell.Plain), "Confetti");
            _lib.casing = Keep(new MeshBuf().Cylinder(Vector3.down * 0.011f, 0.0052f, 0.0045f, 0.022f, 7, Cell.Gold), "Casing");
            // the foam dart of the kit, nose forward
            _lib.dart = Keep(new MeshBuf().Add(Model(Blaster + "bullet-foam-tip.fbx"), Matrix4x4.TRS(Vector3.back * 0.05f, Quaternion.Euler(90f, 0f, 0f), new Vector3(1.5f, 2.4f, 1.5f)), null, BlasterToPalette), "Dart");

            _lib.ghost = Ghost();
            Zombies();
            _lib.sounds = Banks();
        }

        /// <summary>Colours of the Blaster Kit's texture -> the same colours in the palette.</summary>
        static Cell BlasterToPalette(Vector3 _, Cell c)
        {
            if (c.row == 1) return new Cell(c.col + 6, 1);
            if (c.row == 2)
            {
                switch (c.col)
                {
                    case 0: case 1: return new Cell(c.col + 6, 2);
                    case 2: case 3: return new Cell(c.col + 6, 2);
                    case 4: case 5: return new Cell(c.col + 6, 2);
                    case 6: case 7: return new Cell(c.col + 6, 2);
                    case 8: case 9: return new Cell(c.col + 6, 2);
                    default: return new Cell(c.col - 10, 1); // red, blue, light blue
                }
            }
            if (c.row == 3)
            {
                if (c.col < 2) return new Cell(12 + c.col, 3);
                if (c.col < 10) return new Cell(c.col + 6, 3);
                return new Cell(c.col - 10, 2);
            }
            return Cell.Dark;
        }

        static ZBank[] Banks()
        {
            var list = new List<ZBank>();
            void Bank(string name, float volume, string folder, params string[] files) =>
                list.Add(new ZBank { name = name, volume = volume, clips = files.Select(f => Load<AudioClip>(folder + f + (File.Exists(folder + f + ".wav") ? ".wav" : ".ogg"))).ToArray() });
            string[] N(string stem, int from, int to, string format = "0") { var r = new List<string>(); for (int i = from; i <= to; i++) r.Add(stem + i.ToString(format)); return r.ToArray(); }

            Bank("pistol", 0.95f, Own, N("pistol_", 0, 2));
            Bank("mg", 0.75f, Own, N("mg_", 0, 3));
            Bank("groan", 0.75f, Own, N("groan_", 0, 3));
            Bank("hurt", 0.8f, Own, N("hurt_", 0, 2));
            Bank("die", 0.9f, Own, N("die_", 0, 2));
            Bank("attack", 0.9f, Own, N("attack_", 0, 1));
            Bank("rise", 0.8f, Own, "rise_0");
            Bank("pop", 0.9f, Own, N("pop_", 0, 2));
            Bank("headshot", 0.8f, Own, "headshot");
            Bank("blip", 0.6f, Own, "blip");
            Bank("ghost", 0.7f, Own, "ghost");
            Bank("bonk", 1f, Own, "bonk");
            Bank("owl", 0.6f, Own, "owl");
            Bank("hit", 0.8f, Sounds, N("impactPunch_medium_", 0, 3, "000"));
            Bank("wood", 1f, Sounds, N("impactWood_heavy_", 0, 4, "000"));
            Bank("plank", 0.7f, Sounds, N("impactPlank_medium_", 0, 2, "000"));
            Bank("crack", 1f, Sounds, N("impactPlank_medium_", 3, 4, "000"));
            Bank("dirt", 0.7f, Sounds, N("footstep_grass_", 0, 4, "000"));
            Bank("step", 0.6f, Sounds, N("impactSoft_medium_", 0, 2, "000"));
            Bank("casing", 0.5f, Sounds, N("impactGeneric_light_", 0, 2, "000"));
            Bank("magout", 0.7f, Sounds, "impactMetal_light_001");
            Bank("magin", 0.8f, Sounds, "impactMetal_medium_000");
            Bank("rack", 0.8f, Sounds, "impactMetal_light_000", "impactMetal_light_002");
            Bank("empty", 0.8f, Sounds, "click_002");
            Bank("switch", 0.8f, Sounds, "switch_002", "switch_004");
            Bank("toggle", 0.8f, Sounds, "toggle_002");
            Bank("pumpkin", 0.9f, Sounds, N("impactSoft_heavy_", 0, 2, "000"));
            Bank("boom", 0.8f, Sounds, "explosionCrunch_000");
            Bank("thump", 1f, Sounds, "lowFrequency_explosion_001");
            Bank("start", 0.9f, Sounds, "jingles_PIZZI16");
            Bank("wave", 0.8f, Sounds, "jingles_PIZZI07");
            Bank("clear", 0.9f, Sounds, "jingles_PIZZI10");
            Bank("win", 0.9f, Sounds, "jingles_STEEL10");
            Bank("over", 0.9f, Sounds, "jingles_PIZZI14");
            return list.ToArray();
        }

        // ---- ghost and zombies -------------------------------------------------------------------------------------------------------------------------

        static GameObject Ghost()
        {
            var root = new GameObject("Ghost");
            var model = Load<GameObject>(Grave + "character-ghost.fbx");
            Transform Copy(string node, Transform parent)
            {
                var s = model.GetComponentsInChildren<Transform>(true).First(t => t.name == node);
                return Part(node, parent, s.GetComponent<MeshFilter>().sharedMesh, s.localPosition, null, _ghostly, false).transform;
            }
            var torso = Copy("torso", root.transform);
            torso.localPosition = Vector3.zero;
            Copy("arm-left", torso);
            Copy("arm-right", torso);
            var p = PrefabUtility.SaveAsPrefabAsset(root, Gen + "/Ghost.prefab");
            Object.DestroyImmediate(root);
            return p;
        }

        struct Look { public string name; public Cell shirt, pants, skin, hair; }

        static void Zombies()
        {
            Look L(string n, Cell shirt, Cell pants, Cell skin, Cell hair) => new Look { name = n, shirt = shirt, pants = pants, skin = skin, hair = hair };
            var normal = new[]
            {
                L("Zombie Lavender", Cell.Lavender, Cell.Salmon, Cell.Green, Cell.Dark),
                L("Zombie Pink", Cell.Candy, Cell.Blue, Cell.Green, Cell.Brown),
                L("Zombie Blue", Cell.SkyBlue, Cell.Brown, Cell.AquaSkin, Cell.Dark),
                L("Zombie Red", Cell.Coral, Cell.Slate, Cell.Green, Cell.Ink),
            };
            var kids = new[] { L("Kid Yellow", Cell.Gold, Cell.Teal, Cell.KidSkin, Cell.Brown), L("Kid Purple", Cell.Pink, Cell.Violet, Cell.KidSkin, Cell.Dark) };
            var heads = new[] { L("Pumpkin Violet", Cell.Violet, Cell.Dark, Cell.Green, Cell.Dark), L("Pumpkin Green", Cell.Teal, Cell.Brown, Cell.AquaSkin, Cell.Dark) };
            var bigs = new[] { L("Big Overall", Cell.Crimson, Cell.Blue, Cell.BigSkin, Cell.Ink) };

            _lib.normal = normal.Select(l => Zombie(l, ZombieKind.Normal, z => { })).ToArray();
            _lib.kid = kids.Select(l => Zombie(l, ZombieKind.Kid, z =>
            {
                z.health = 2f; z.speed = 1.15f; z.size = 0.84f; z.score = 15; z.voice = 1.5f; z.rest = 1.0f; z.knock = 0.14f;
            })).ToArray();
            _lib.pumpkin = heads.Select(l => Zombie(l, ZombieKind.Pumpkin, z =>
            {
                z.health = 5f; z.speed = 0.68f; z.size = 1.18f; z.score = 20; z.voice = 0.85f; z.helmetHealth = 6f; z.knock = 0.07f;
            })).ToArray();
            _lib.big = bigs.Select(l => Zombie(l, ZombieKind.Big, z =>
            {
                z.health = 18f; z.speed = 0.5f; z.size = 1.72f; z.score = 50; z.voice = 0.58f; z.bite = 2; z.rest = 1.7f; z.knock = 0.02f;
            })).ToArray();
        }

        static ZZombie Zombie(Look look, ZombieKind kind, System.Action<ZZombie> numbers)
        {
            var model = Load<GameObject>(Grave + "character-zombie.fbx");
            var nodes = model.GetComponentsInChildren<Transform>(true);
            Transform Node(string n) => nodes.First(t => t.name == n);

            // shirt (15,3), trousers (3,2), skin (11,2), hair and shoes (9,3): shoes stay dark
            Cell Recolour(string part, Vector3 at, Cell c)
            {
                if (c.Is(15, 3)) return look.shirt;
                if (c.Is(3, 2)) return look.pants;
                if (c.Is(11, 2)) return look.skin;
                if (c.Is(9, 3)) return part == "head" ? look.hair : Cell.Dark;
                return c;
            }
            Mesh M(string n)
            {
                string key = look.name + "/" + n;
                if (!Cache.TryGetValue(key, out var m))
                    Cache[key] = m = Keep(new MeshBuf().Add(Node(n).GetComponent<MeshFilter>().sharedMesh, Matrix4x4.identity, null, (p, c) => Recolour(n, p, c)), $"{look.name} {n}");
                return m;
            }

            var root = new GameObject(look.name);
            root.layer = ZLayers.Body;
            var z = root.AddComponent<ZZombie>();
            z.kind = kind;
            z.body = Empty("Body", root.transform);
            z.legL = Part("leg-left", z.body, M("leg-left"), Node("leg-left").localPosition).transform;
            z.legR = Part("leg-right", z.body, M("leg-right"), Node("leg-right").localPosition).transform;
            z.torso = Part("torso", z.body, M("torso"), Node("torso").localPosition).transform;
            z.armL = Part("arm-left", z.torso, M("arm-left"), Node("arm-left").localPosition).transform;
            z.armR = Part("arm-right", z.torso, M("arm-right"), Node("arm-right").localPosition).transform;
            z.head = Part("head", z.torso, M("head"), Node("head").localPosition).transform;
            if (kind == ZombieKind.Kid) z.head.localScale = Vector3.one * 1.14f;
            if (kind == ZombieKind.Pumpkin)
            {
                z.helmet = Part("pumpkin", z.head, Model(Grave + "pumpkin-carved.fbx"), new Vector3(0f, -0.035f, 0.01f)).transform;
                z.helmet.localScale = Vector3.one * 1.46f;
            }
            numbers(z);

            BoxCollider Box(Transform on, Vector3 c, Vector3 s, bool isHead)
            {
                var g = new GameObject(isHead ? "Head box" : "Body box") { layer = ZLayers.Body };
                g.transform.SetParent(on, false);
                var b = g.AddComponent<BoxCollider>();
                b.isTrigger = true;
                b.center = c; b.size = s;
                var h = g.AddComponent<ZHitBox>();
                h.zombie = z; h.head = isHead;
                return b;
            }
            Vector3 headSize = kind == ZombieKind.Pumpkin ? new Vector3(0.52f, 0.48f, 0.52f) : new Vector3(0.45f, 0.42f, 0.40f);
            z.boxes = new Collider[]
            {
                Box(z.head, new Vector3(0f, 0.20f, 0.01f), headSize, true),
                Box(z.torso, new Vector3(0f, 0.0f, 0.02f), new Vector3(0.36f, 0.45f, 0.32f), false),
            };
            z.renderers = root.GetComponentsInChildren<MeshRenderer>(true);
            z.source = root.AddComponent<ZHapticSource>();
            z.source.frame = root.transform;
            z.source.centre = new Vector3(0f, 0.44f * z.size, 0.05f);
            z.source.towardsCamera = new Vector3(0f, 0.25f, 1f);
            z.source.radius = 0.60f * z.size;
            z.source.parts = root.GetComponentsInChildren<MeshFilter>(true);
            z.source.fullScale = ZombieScale; z.source.floor = 0.18f; // walking alone is hardly felt, a hit or a blow is
            var saved = PrefabUtility.SaveAsPrefabAsset(root, $"{Gen}/{look.name}.prefab");
            Object.DestroyImmediate(root);
            return saved.GetComponent<ZZombie>();
        }

        // raw phase motion that means full vibration (measured with ZombieGameCheck.Measure)
        public const float PistolScale = 1.1f, MachineGunScale = 1.5f, ZombieScale = 1.35f, PanelScale = 0.6f, PumpkinScale = 1.5f;
    }
}
