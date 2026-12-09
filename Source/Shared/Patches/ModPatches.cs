using Battle.DiceAttackEffect;
using HarmonyLib;
using LOR_DiceSystem;
using Mod;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Workshop;

namespace TESTMod;

public static class ModPatches
{
    #region 骰子特效

    [HarmonyPatch(typeof(DiceEffectManager), nameof(DiceEffectManager.CreateBehaviourEffect))]
    public static class DiceEffectManager_CreateBehaviourEffect
    {
        [HarmonyPrefix]
        public static bool Prefix(ref DiceAttackEffect __result, string resource, float scaleFactor, BattleUnitView self, BattleUnitView target, float time)
        {
            if (resource == null || !ModResources.DiceEffects.TryGetValue(resource, out var type)) return true;

            var effect = (DiceAttackEffect)new GameObject().AddComponent(type);
            effect.Initialize(self, target, time);
            effect.SetScale(scaleFactor);
            __result = effect;
            return false;
        }
    }

    #endregion

    #region 传统工坊皮肤

    [HarmonyPatch(typeof(BookXmlInfo), nameof(BookXmlInfo.GetThumbSprite))]
    public static class BookXmlInfo_GetThumbSprite
    {
        private static readonly Dictionary<string, Sprite> Thumbnails = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);

        [HarmonyPostfix]
        public static void Postfix(BookXmlInfo __instance, ref Sprite __result)
        {
            if (__instance == null || __instance.id.packageId != ModInitializer.PackageId) return;
            string skin = __instance.CharacterSkin?.FirstOrDefault();
            if (string.IsNullOrEmpty(skin)) return;

            if (!Thumbnails.TryGetValue(skin, out Sprite sprite))
            {
                Texture2D texture = null;
                try
                {
                    string file = Path.Combine(ModInitializer.AssemblyDirectory, "..", "Resource", "CharacterSkin", skin, "Thumb.png");
                    if (File.Exists(file))
                    {
                        texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        if (texture.LoadImage(File.ReadAllBytes(file)))
                        {
                            sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
                            sprite.name = ModInitializer.PackageId + "_Thumb_" + skin;
                        }
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError("[" + ModInitializer.PackageId + "][核心书页缩略图] " + skin + ": " + e);
                }
                if (sprite == null && texture != null) UnityEngine.Object.Destroy(texture);
                // 缺失或加载失败也缓存，避免每次刷新UI重复读取磁盘。
                Thumbnails[skin] = sprite;
            }
            if (sprite != null) __result = sprite;
        }
    }

    [HarmonyPatch(typeof(BookModel), nameof(BookModel.GetThumbSprite))]
    public static class BookModel_GetThumbSprite
    {
        [HarmonyPostfix]
        public static void Postfix(BookModel __instance, ref Sprite __result) => BookXmlInfo_GetThumbSprite.Postfix(__instance?.ClassInfo, ref __result);
    }

    [HarmonyPatch(typeof(WorkshopSkinDataSetter), nameof(WorkshopSkinDataSetter.SetData), new Type[] { typeof(WorkshopSkinData) })]
    public static class WorkshopSkinDataSetter_SetData
    {
        [HarmonyPrefix]
        public static void Prefix(WorkshopSkinDataSetter __instance, WorkshopSkinData data)
        {
            if (data?.dic == null || data.contentFolderIdx != ModInitializer.PackageId) return;
            CharacterAppearance appearance = __instance.Appearance;
            if (appearance._motionList.Count == 0) return;
            bool added = false;
            foreach (ActionDetail action in data.dic.Keys)
            {
                if (appearance.GetCharacterMotion(action) != null) continue;
                GameObject newObj = UnityEngine.Object.Instantiate(appearance._motionList[0].gameObject, appearance._motionList[0].transform.parent);
                newObj.name = "Custom_" + action;
                CharacterMotion motion = newObj.GetComponent<CharacterMotion>();
                motion.actionDetail = action;
                motion.motionSpriteSet.Clear();
                motion.motionSpriteSet.Add(new SpriteSet(motion.transform.GetChild(1).GetComponent<SpriteRenderer>(), CharacterAppearanceType.Body));
                motion.motionSpriteSet.Add(new SpriteSet(motion.transform.GetChild(0).GetChild(0).GetComponent<SpriteRenderer>(), CharacterAppearanceType.Head));
                motion.motionSpriteSet.Add(new SpriteSet(motion.transform.GetChild(2).GetComponent<SpriteRenderer>(), CharacterAppearanceType.Body));
                appearance._motionList.Add(motion);
                added = true;
            }
            if (added)
            {
                appearance._initialized = false;
                appearance.Initialize("");
            }
        }
    }

    [HarmonyPatch(typeof(BattleUnitView), nameof(BattleUnitView.ChangeSkin), new Type[] { typeof(string) })]
    public static class BattleUnitView_ChangeSkin
    {
        [HarmonyPostfix]
        private static void Postfix(BattleUnitView __instance, string charName)
        {
            if (string.IsNullOrWhiteSpace(charName)) return;
            if (Singleton<CustomizingBookSkinLoader>.Instance.GetWorkshopBookSkinData(ModInitializer.PackageId, charName) == null) return;
            BookXmlInfo book = __instance?.model?.Book?.ClassInfo;
            if (book?.motionSoundList == null || book.motionSoundList.Count == 0) return;
            __instance.charAppearance?.soundInfo?.SetMotionSounds(book.motionSoundList, ModUtil.GetMotionSoundPath(Singleton<ModContentManager>.Instance.GetModPath(book.id.packageId)));
        }
    }

    #endregion

    #region 本地化

    [HarmonyPatch(typeof(TextDataModel), nameof(TextDataModel.InitTextData))]
    public static class TextDataModel_InitTextData
    {
        [HarmonyPostfix]
        public static void Postfix() => ModLocalization.Load();
    }

    /// <summary>优先读取当前语言剧情，其次中文剧情，最后读取 StoryText 根目录中的旧版剧情文件。</summary>
    private static string ResolveStoryTextPath(string modPath, string storyFile)
    {
        if (string.IsNullOrEmpty(storyFile)) return null;

        string storyDir = Path.Combine(modPath, "Data", "StoryText");
        List<string> candidates = new List<string>();
        string language = TextDataModel.CurrentLanguage;
        if (!string.IsNullOrEmpty(language))
        {
            candidates.Add(Path.Combine(storyDir, language, storyFile));
            if (language != "cn") candidates.Add(Path.Combine(storyDir, "cn", storyFile));
        }
        candidates.Add(Path.Combine(storyDir, storyFile));

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    [HarmonyPatch(typeof(StorySerializer), nameof(StorySerializer.LoadStageStory))]
    public static class StorySerializer_LoadStageStory
    {
        [HarmonyPriority(Priority.First + 200)]
        [HarmonyPrefix]
        public static bool Prefix(StageStoryInfo stageStoryInfo, ref bool __result)
        {
            if (stageStoryInfo == null || !stageStoryInfo.IsMod || stageStoryInfo.packageId != ModInitializer.PackageId) return true;
            try
            {
                string modPath = Singleton<ModContentManager>.Instance.GetModPath(stageStoryInfo.packageId);
                if (string.IsNullOrEmpty(modPath)) return true;

                string storyPath = ResolveStoryTextPath(modPath, stageStoryInfo.story);
                string effectPath = Path.Combine(modPath, "Data", "StoryEffect", stageStoryInfo.story);
                if (storyPath != null && StorySerializer.LoadStoryFile(storyPath, effectPath, modPath))
                {
                    __result = true;
                    return false;
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{ModInitializer.PackageId}][剧情多语言] LoadStageStory 处理异常：" + ex);
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(StorySerializer), nameof(StorySerializer.HasEffectFile))]
    public static class StorySerializer_HasEffectFile
    {
        [HarmonyPriority(Priority.First + 200)]
        [HarmonyPrefix]
        public static bool Prefix(StageStoryInfo stageStoryInfo, ref bool __result)
        {
            if (stageStoryInfo == null || !stageStoryInfo.IsMod || stageStoryInfo.packageId != ModInitializer.PackageId) return true;
            try
            {
                string modPath = Singleton<ModContentManager>.Instance.GetModPath(stageStoryInfo.packageId);
                __result = !string.IsNullOrEmpty(modPath) && ResolveStoryTextPath(modPath, stageStoryInfo.story) != null;
                return false;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{ModInitializer.PackageId}][剧情多语言] HasEffectFile 处理异常：" + ex);
            }
            return true;
        }
    }

    #endregion
}
