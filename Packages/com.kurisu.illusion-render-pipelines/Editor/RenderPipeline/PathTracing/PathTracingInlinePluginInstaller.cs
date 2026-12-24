using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Illusion.Rendering.Editor
{
    internal static class PathTracingInlinePluginInstaller
    {
        private const string PluginName = "GfxPluginIllusionRHI.dll";
        private const string SourceFolder = "Packages/com.kurisu.unityrhi/Plugins/x86_64/";
        private const string InstalledFolder = PathTracingInlineGenerator.OutputFolder + "/Plugins/x86_64/";
        internal const string InstalledPath = InstalledFolder + PluginName;

        private static readonly string[] s_RuntimeFiles = { "D3D12/D3D12Core.dll", "D3D12/d3d12SDKLayers.dll" };

        [InitializeOnLoadMethod]
        private static void Initialize()
        {
            EditorApplication.delayCall += Install;
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredEditMode)
                return;

            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.delayCall += Install;
        }

        internal static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                EditorApplication.playModeStateChanged += OnPlayModeChanged;
                return;
            }

            if (!PathTracingInlineGenerator.IsEnabled)
                return;
            string previousPath = InstalledFolder + "GfxPluginUnityRhiBindless.dll";
            if (AssetImporter.GetAtPath(previousPath) is PluginImporter previous)
            {
                if (previous.GetCompatibleWithEditor() || previous.GetCompatibleWithPlatform(BuildTarget.StandaloneWindows64))
                {
                    previous.SetCompatibleWithAnyPlatform(false);
                    previous.SetCompatibleWithEditor(false);
                    previous.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows64, false);
                    previous.SaveAndReimport();
                }
            }
            bool changed = false;
            foreach (string file in s_RuntimeFiles)
                changed |= Copy(file, false);
            changed |= Copy(PluginName, true);
            if (!changed)
                return;
            const string message = "IllusionRP updated the ray tracing plugin. Restart the Editor to use the new version.";
            if (Application.isBatchMode)
            {
                IllusionLog.Warning(message);
                return;
            }
            if (EditorUtility.DisplayDialog("IllusionRP", message, "Restart", "Later") &&
                EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorApplication.OpenProject(Directory.GetCurrentDirectory());
        }

        private static bool Copy(string file, bool editor)
        {
            string source = FileUtil.GetPhysicalPath(SourceFolder + file);
            string installed = InstalledFolder + file;
            if (!File.Exists(source))
                return false;
            byte[] bytes = File.ReadAllBytes(source);
            bool installedExists = File.Exists(installed);
            if (installedExists && bytes.AsSpan().SequenceEqual(File.ReadAllBytes(installed)))
                return false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(installed));
                string staged = FileUtil.GetUniqueTempPathInProject();
                File.WriteAllBytes(staged, bytes);
                if (installedExists)
                {
                    // Windows can rename a loaded DLL but not overwrite it. Keep the mapped image in Unity's Temp until exit.
                    string backup = FileUtil.GetUniqueTempPathInProject();
                    try
                    {
                        File.Replace(staged, installed, backup);
                    }
                    catch (IOException) when (!File.Exists(installed) && File.Exists(backup))
                    {
                        File.Move(backup, installed);
                        throw;
                    }
                }
                else
                    File.Move(staged, installed);
            }
            catch (IOException exception)
            {
                IllusionLog.Warning($"Inline Ray Tracing: Could not install '{file}': {exception.Message}");
                return false;
            }
            AssetDatabase.ImportAsset(installed);
            if (AssetImporter.GetAtPath(installed) is PluginImporter importer)
            {
                importer.SetCompatibleWithAnyPlatform(false);
                importer.SetCompatibleWithEditor(editor);
                importer.SetEditorData("CPU", "x86_64");
                importer.SetEditorData("OS", "Windows");
                importer.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows64, true);
                importer.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows, false);
                importer.SetCompatibleWithPlatform(BuildTarget.StandaloneLinux64, false);
                importer.SetCompatibleWithPlatform(BuildTarget.StandaloneOSX, false);
                importer.SetPlatformData(BuildTarget.StandaloneWindows64, "CPU", "x86_64");
                importer.isPreloaded = editor;
                importer.SaveAndReimport();
            }
            return true;
        }
    }
}
