using HarmonyLib;
using System;
using System.IO;
using System.Reflection;
using System.Xml;
using UnityEngine;

namespace TESTMod;

public sealed class ModInitializer : global::ModInitializer
{
    internal static readonly Assembly Assembly = typeof(ModInitializer).Assembly;
    internal static readonly string AssemblyDirectory = Path.GetDirectoryName(new Uri(Assembly.CodeBase).LocalPath);
    internal static readonly string ErrorLog = Path.Combine(AssemblyDirectory, "Error.txt");

    public static string PackageId { get; private set; }

    public override void OnInitializeMod()
    {
        var manifest = new XmlDocument();
        manifest.Load(Path.Combine(AssemblyDirectory, "..", "StageModInfo.xml"));
        PackageId = manifest.SelectSingleNode("/NormalInvitation/Workshop/ID")?.InnerText.Trim();
        if (string.IsNullOrWhiteSpace(PackageId)) throw new InvalidDataException("StageModInfo.xml 缺少 Workshop/ID。");

        var initLog = Path.Combine(AssemblyDirectory, "Init.log");
        try
        {
            File.WriteAllText(initLog, "");
            File.WriteAllText(ErrorLog, "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.LogWarning($"[{PackageId}] 无法重置初始化日志：{ex.Message}");
        }

        Run("Artwork", () => ModResources.InitializeArtWorks(new DirectoryInfo(Path.Combine(AssemblyDirectory, "Artwork"))));
        Run("AssetBundles", () => ModResources.AddAssets(new DirectoryInfo(Path.Combine(AssemblyDirectory, "AB"))));
        Run("AudioClips", () => ModResources.AddAudioClips(new DirectoryInfo(Path.Combine(AssemblyDirectory, "AudioClips"))));
        Run("DiceEffects", ModResources.AddDiceEffect);
        Run("WorkshopSkins", () => WorkshopSkins.LoadCustomSkins(PackageId, AssemblyDirectory));
        Run("Formation", ModLocalization.LoadFormation);
        Run("Harmony", RegisterPatches);
        Run("Localization", ModLocalization.Load);

        void Run(string step, Action action)
        {
            try
            {
                action();
                AppendLog(initLog, $"[{step}] OK");
            }
            catch (Exception ex)
            {
                LogError(step, ex);
            }
        }
    }

    private static void RegisterPatches()
    {
        var harmony = new Harmony(PackageId);
        foreach (Type type in AccessTools.GetTypesFromAssembly(Assembly))
        {
            if (!type.IsDefined(typeof(HarmonyPatch), inherit: false)) continue;
            try
            {
                harmony.CreateClassProcessor(type).Patch();
            }
            catch (Exception ex)
            {
                LogError($"Harmony/{type.FullName}", ex);
            }
        }
    }

    internal static void LogError(string step, Exception exception)
    {
        Debug.LogError($"[{PackageId}][{step}] {exception}");
        AppendLog(ErrorLog, $"[{step}] {exception}");
    }

    private static void AppendLog(string file, string line)
    {
        try
        {
            File.AppendAllText(file, line + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.LogWarning($"[{PackageId}] {ex.Message}");
        }
    }
}
