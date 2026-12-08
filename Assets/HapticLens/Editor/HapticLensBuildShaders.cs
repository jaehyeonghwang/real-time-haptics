using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

namespace HapticLens.EditorTools
{
    /// <summary>
    /// The VR panel and hand markers create their materials at run time with Shader.Find, which only works in a
    /// player if the shader is in the build: add them to Graphics Settings > Always Included Shaders before a build.
    /// </summary>
    class HapticLensBuildShaders : IPreprocessBuildWithReport
    {
        static readonly string[] Shaders = { "Unlit/Texture", "Unlit/Color" };
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report) => Ensure();

        [MenuItem("HapticLens/Setup/Include Panel Shaders In Builds", priority = 102)]
        public static void Ensure()
        {
            var gs = AssetDatabase.LoadAssetAtPath<GraphicsSettings>("ProjectSettings/GraphicsSettings.asset");
            if (gs == null) return;
            var so = new SerializedObject(gs);
            var list = so.FindProperty("m_AlwaysIncludedShaders");
            bool changed = false;
            foreach (var name in Shaders)
            {
                var shader = Shader.Find(name);
                if (shader == null) continue;
                bool present = false;
                for (int i = 0; i < list.arraySize; i++)
                    if (list.GetArrayElementAtIndex(i).objectReferenceValue == shader) { present = true; break; }
                if (present) continue;
                list.InsertArrayElementAtIndex(list.arraySize);
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
                changed = true;
                Debug.Log($"[HapticLens] Added {name} to Always Included Shaders");
            }
            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssets();
            }
        }
    }
}
