using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Xml;
using System.Xml.Serialization;
using Battle.DiceAttackEffect;
using HarmonyLib;
using LOR_DiceSystem;
using LOR_XML;
using NAudio.Wave;
using TESTMod.Shared.Patches;
using UnityEngine;

namespace TESTMod;

public sealed class ModEntry : ModInitializer
{
    #region 初始化入口

    internal static readonly Assembly Assembly = typeof(ModEntry).Assembly;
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

        Run("Artwork", () => InitializeArtWorks(new DirectoryInfo(Path.Combine(AssemblyDirectory, "Artwork"))));
        Run("AssetBundles", () => AddAssets(new DirectoryInfo(Path.Combine(AssemblyDirectory, "AB"))));
        Run("AudioClips", () => AddAudioClips(new DirectoryInfo(Path.Combine(AssemblyDirectory, "AudioClips"))));
        Run("DiceEffects", AddDiceEffect);
        Run("WorkshopSkins", () => WorkshopSkins.LoadCustomSkins(PackageId, AssemblyDirectory));
        Run("Formation", LoadFormation);

        Run("Harmony", () => RegisterPatches(typeof(BaseModPatches).Namespace));
        Run("Localization", AddLocalize);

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

    #endregion

    #region 补丁注册

    private static void RegisterPatches(string patchNamespace)
    {
        var harmony = new Harmony(PackageId);
        foreach (Type type in AccessTools.GetTypesFromAssembly(Assembly))
        {
            if (type.Namespace != patchNamespace || !type.IsDefined(typeof(HarmonyPatch), inherit: false)) continue;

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

    #endregion

    #region 日志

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

    #endregion

    #region 阵型加载

    private static void LoadFormation()
    {
        string file = Path.Combine(AssemblyDirectory, "..", "Data", "FormationInfo.xml");
        if (!File.Exists(file)) return;

        using var reader = new StreamReader(file);
        var root = (FormationXmlRoot)new XmlSerializer(typeof(FormationXmlRoot)).Deserialize(reader);
        if (root?.list == null) return;

        var formations = Singleton<FormationXmlList>.Instance._list;
        foreach (var item in root.list)
        {
            if (item == null) continue;
            int index = formations.FindIndex(existing => existing != null && existing.id == item.id);
            if (index >= 0) formations[index] = item;
            else formations.Add(item);
        }
    }

    #endregion

    #region 本地化

    internal static void AddLocalize()
    {
        string language = TextDataModel.CurrentLanguage;

        // --- 仅错误输出：统一错误记录 ---
        void LogError(string step, Exception ex, string file = null)
        {
            string where = string.IsNullOrEmpty(file) ? step : $"{step} | {Path.GetFileName(file)}";
            string msg = $"[{PackageId}][本地化][{step}]<失败：{ex.GetType().Name}: {ex.Message}{(string.IsNullOrEmpty(file) ? string.Empty : $" | 文件={Path.GetFileName(file)}")}>";
            UnityEngine.Debug.LogError(msg);
            try
            {
                File.AppendAllText(ErrorLog, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {where}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
            }
            catch
            {
            }
        }

        void Run(string step, Action act)
        {
            try
            {
                act();
            }
            catch (Exception ex)
            {
                LogError(step, ex);
            }
        }

        void ForEachFile(string step, string category, Action<string> perFile)
        {
            string dir = Path.Combine(AssemblyDirectory, "Localize", language, category);
            if (!Directory.Exists(dir)) return;
            List<string> files = new(Directory.EnumerateFiles(dir, "*.xml"));
            files.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string file in files)
            {
                try
                {
                    perFile(file);
                }
                catch (Exception ex)
                {
                    LogError(step, ex, file);
                }
            }
        }

        // --- 基础检查（出错才打印） ---
        if (string.IsNullOrEmpty(AssemblyDirectory) || string.IsNullOrEmpty(language))
        {
            LogError("前置检查", new Exception($"path 或 Language 为空。path='{AssemblyDirectory ?? "null"}', Language='{language ?? "null"}'"));
            return;
        }

        // --- 1. BattleEffectTexts ---
        Run("1.EffectTexts", () =>
        {
            BattleEffectTextsXmlList inst = Singleton<BattleEffectTextsXmlList>.Instance;
            Dictionary<string, BattleEffectText> effectDict = inst._dictionary;
            if (effectDict == null) throw new Exception("BattleEffectTextsXmlList._dictionary 为空");
            XmlSerializer ser = new(typeof(BattleEffectTextRoot));
            ForEachFile("1.EffectTexts", "EffectTexts", file =>
            {
                using (StreamReader sr = new(file))
                {
                    BattleEffectTextRoot root = (BattleEffectTextRoot)ser.Deserialize(sr);
                    if (root?.effectTextList == null) return;
                    foreach (BattleEffectText item in root.effectTextList)
                    {
                        if (item == null || string.IsNullOrEmpty(item.ID)) continue;
                        effectDict[item.ID] = item; // 覆盖写，避免 Add 重复崩溃
                    }
                }
            });
        });
        // --- 2. BattleCardAbilities ---
        Run("2.BattleCardAbilities", () =>
        {
            BattleCardAbilityDescXmlList inst = Singleton<BattleCardAbilityDescXmlList>.Instance;
            Dictionary<string, BattleCardAbilityDesc> missing = new();
            XmlSerializer ser = new(typeof(LOR_XML.BattleCardAbilityDescRoot));
            ForEachFile("2.BattleCardAbilities", "BattleCardAbilities", file =>
            {
                using (StreamReader sr = new(file))
                {
                    BattleCardAbilityDescRoot root = (LOR_XML.BattleCardAbilityDescRoot)ser.Deserialize(sr);
                    if (root?.cardDescList == null) return;
                    foreach (BattleCardAbilityDesc cardDesc in root.cardDescList)
                    {
                        if (cardDesc == null || string.IsNullOrWhiteSpace(cardDesc.id)) continue;
                        BattleCardAbilityDesc data = inst.GetData(cardDesc.id);
                        if (data != null) data.desc = cardDesc.desc ?? new List<string>();
                        else
                        {
                            cardDesc.desc = cardDesc.desc ?? new List<string>();
                            missing[cardDesc.id] = cardDesc;
                        }
                    }
                }
            });
            if (missing.Count > 0) inst.AddByMode(PackageId, missing);
        });
        // --- 3. BattleDialogues ---
        Run("3.BattleDialogues", () =>
        {
            var inst = Singleton<BattleDialogXmlList>.Instance;
            var characters = new Dictionary<int, BattleDialogCharacter>();
            var serializer = new XmlSerializer(typeof(BattleDialogRoot));

            ForEachFile("3.BattleDialogues", "BattleDialogues", file =>
            {
                using var reader = new StreamReader(file);
                var root = (BattleDialogRoot)serializer.Deserialize(reader);
                if (root == null) return;
                if (!string.IsNullOrEmpty(root.groupName))
                {
                    inst._dictionary[root.groupName] = root;
                    return;
                }

                // 原版工坊对白以包 ID 和书页 ID 登记，不要求声明 groupName。
                if (root.characterList == null) return;
                foreach (var character in root.characterList)
                {
                    character.workshopId = PackageId;
                    character.bookId = int.Parse(character.characterID, System.Globalization.CultureInfo.InvariantCulture);
                    characters[character.bookId] = character;
                }
            });

            if (characters.Count == 0) return;
            if (inst._dictionary.TryGetValue(BattleDialogXmlList.WorkshopDictionaryKey, out var workshop))
                workshop.characterList.RemoveAll(character => character.workshopId == PackageId && characters.ContainsKey(character.bookId));
            inst.AddDialogByMod(new List<BattleDialogCharacter>(characters.Values));
        });

        // --- 4. Etc ---
        Run("4.Etc", () =>
        {
            ForEachFile("4.Etc", "etc", file =>
            {
                XmlDocument xml = new();
                xml.Load(file);
                XmlNodeList nodes = xml.SelectNodes("localize/text");
                if (nodes == null) return;
                foreach (XmlNode n in nodes)
                {
                    string idAttr = n?.Attributes?["id"]?.InnerText;
                    if (string.IsNullOrEmpty(idAttr)) continue;
                    TextDataModel.textDic[idAttr] = n.InnerText; // 覆盖写，避免重复 Add 崩溃
                }
            });
        });
        // --- 5. BattlesCards ---
        Run("5.BattlesCards", () =>
        {
            Dictionary<LorId, BattleCardDesc> cardDescDict = Singleton<BattleCardDescXmlList>.Instance._dictionary;
            if (cardDescDict == null) throw new Exception("BattleCardDescXmlList._dictionary 为空");
            XmlSerializer ser = new(typeof(BattleCardDescRoot));
            ForEachFile("5.BattlesCards", "BattlesCards", file =>
            {
                BattleCardDescRoot root;
                using (StreamReader sr = new(file))
                    root = (BattleCardDescRoot)ser.Deserialize(sr);
                if (root?.cardDescList == null) return;
                // 建表：cardID -> cardName
                Dictionary<int, string> nameById = new();
                foreach (BattleCardDesc d in root.cardDescList)
                {
                    if (d == null) continue;
                    cardDescDict[new LorId(PackageId, d.cardID)] = d;
                    nameById[d.cardID] = d.cardName;
                }

                // Workshop 卡牌
                Dictionary<string, List<DiceCardXmlInfo>> allWorkshop = ItemXmlDataList.instance.GetAllWorkshopData();
                if (allWorkshop != null && allWorkshop.TryGetValue(PackageId, out List<DiceCardXmlInfo> wkCards))
                {
                    foreach (DiceCardXmlInfo card in wkCards)
                    {
                        if (card == null) continue;
                        if (nameById.TryGetValue(card.id.id, out string nm)) card.workshopName = nm;
                    }
                }

                // 本地卡表
                foreach (DiceCardXmlInfo card in ItemXmlDataList.instance.GetCardList().FindAll(x => x.id.packageId == PackageId))
                {
                    if (nameById.TryGetValue(card.id.id, out string nm))
                    {
                        card.workshopName = nm;
                        DiceCardXmlInfo item = ItemXmlDataList.instance.GetCardItem(card.id);
                        if (item != null) item.workshopName = nm;
                    }
                }
            });
        });
        // --- 6. CharactersName ---
        Run("6.CharactersName", () =>
        {
            XmlSerializer ser = new(typeof(CharactersNameRoot));
            // Workshop 敌人列表（避免重复取）
            Dictionary<string, List<EnemyUnitClassInfo>> allWorkshop = Singleton<EnemyUnitClassInfoList>.Instance.GetAllWorkshopData();
            if (allWorkshop == null || !allWorkshop.TryGetValue(PackageId, out List<EnemyUnitClassInfo> enemies)) return;
            ForEachFile("6.CharactersName", "CharactersName", file =>
            {
                CharactersNameRoot root;
                using (StreamReader sr = new(file))
                    root = (CharactersNameRoot)ser.Deserialize(sr);
                if (root?.nameList == null) return;
                Dictionary<int, string> nameById = new();
                foreach (CharacterName n in root.nameList)
                {
                    if (n == null) continue;
                    nameById[n.ID] = n.name;
                }

                foreach (EnemyUnitClassInfo enemy in enemies)
                {
                    if (enemy == null) continue;
                    if (nameById.TryGetValue(enemy.id.id, out string nm))
                    {
                        enemy.name = nm;
                        EnemyUnitClassInfo data = Singleton<EnemyUnitClassInfoList>.Instance.GetData(enemy.id);
                        if (data != null) data.name = nm;
                    }
                }
            });
        });
        // --- 7. Books ---
        Run("7.Books", () =>
        {
            Dictionary<string, List<LOR_XML.BookDesc>> bookDescDict = Singleton<BookDescXmlList>.Instance._dictionaryWorkshop;
            if (bookDescDict == null) throw new Exception("BookDescXmlList._dictionaryWorkshop 为空");
            XmlSerializer ser = new(typeof(BookDescRoot));
            ForEachFile("7.Books", "Books", file =>
            {
                BookDescRoot root;
                using (StreamReader sr = new(file))
                    root = (BookDescRoot)ser.Deserialize(sr);
                if (root?.bookDescList == null) return;
                Dictionary<int, string> nameById = new();
                foreach (BookDesc b in root.bookDescList)
                {
                    if (b == null) continue;
                    nameById[b.bookID] = b.bookName;
                    if (!bookDescDict.TryGetValue(PackageId, out List<BookDesc> stored) || stored == null)
                    {
                        stored = new List<BookDesc>();
                        bookDescDict[PackageId] = stored;
                    }

                    int index = stored.FindIndex(x => x != null && x.bookID == b.bookID);
                    if (index >= 0) stored[index] = b;
                    else stored.Add(b);
                }

                // Workshop books
                Dictionary<string, List<BookXmlInfo>> wkBooks = Singleton<BookXmlList>.Instance.GetAllWorkshopData();
                if (wkBooks != null && wkBooks.TryGetValue(PackageId, out List<BookXmlInfo> booksWk))
                {
                    foreach (BookXmlInfo book in booksWk)
                    {
                        if (book == null) continue;
                        if (nameById.TryGetValue(book.id.id, out string nm)) book.InnerName = nm;
                    }
                }

                // 本地 books
                foreach (BookXmlInfo book in Singleton<BookXmlList>.Instance.GetList().FindAll(x => x.id.packageId == PackageId))
                {
                    if (nameById.TryGetValue(book.id.id, out string nm))
                    {
                        book.InnerName = nm;
                        BookXmlInfo data = Singleton<BookXmlList>.Instance.GetData(book.id);
                        if (data != null) data.InnerName = nm;
                    }
                }
            });
        });
        // --- 8. DropBooks ---
        Run("8.DropBooks", () =>
        {
            XmlSerializer ser = new(typeof(CharactersNameRoot));
            Dictionary<string, List<DropBookXmlInfo>> wk = Singleton<DropBookXmlList>.Instance.GetAllWorkshopData();
            if (wk == null || !wk.TryGetValue(PackageId, out List<DropBookXmlInfo> wkDrops)) return;
            ForEachFile("8.DropBooks", "DropBooks", file =>
            {
                CharactersNameRoot root;
                using (StreamReader sr = new(file))
                    root = (CharactersNameRoot)ser.Deserialize(sr);
                if (root?.nameList == null) return;
                Dictionary<int, string> nameById = new();
                foreach (CharacterName n in root.nameList)
                {
                    if (n == null) continue;
                    nameById[n.ID] = n.name;
                }

                foreach (DropBookXmlInfo drop in wkDrops)
                {
                    if (drop == null) continue;
                    if (nameById.TryGetValue(drop.id.id, out string nm)) drop.workshopName = nm;
                }

                foreach (DropBookXmlInfo drop in Singleton<DropBookXmlList>.Instance.GetList().FindAll(x => x.id.packageId == PackageId))
                {
                    if (nameById.TryGetValue(drop.id.id, out string nm))
                    {
                        drop.workshopName = nm;
                        DropBookXmlInfo data = Singleton<DropBookXmlList>.Instance.GetData(drop.id);
                        if (data != null) data.workshopName = nm;
                    }
                }
            });
        });
        // --- 9. StageName ---
        Run("9.StageName", () =>
        {
            XmlSerializer ser = new(typeof(CharactersNameRoot));
            Dictionary<string, List<StageClassInfo>> wkStages = Singleton<StageClassInfoList>.Instance.GetAllWorkshopData();
            if (wkStages == null || !wkStages.TryGetValue(PackageId, out List<StageClassInfo> stages)) return;
            ForEachFile("9.StageName", "StageName", file =>
            {
                CharactersNameRoot root;
                using (StreamReader sr = new(file))
                    root = (CharactersNameRoot)ser.Deserialize(sr);
                if (root?.nameList == null) return;
                Dictionary<int, string> nameById = new();
                foreach (CharacterName n in root.nameList)
                {
                    if (n == null) continue;
                    nameById[n.ID] = n.name;
                }

                foreach (StageClassInfo stage in stages)
                {
                    if (stage == null) continue;
                    if (nameById.TryGetValue(stage.id.id, out string nm)) stage.stageName = nm;
                }
            });
        });
        // --- 10. PassiveDesc ---
        Run("10.PassiveDesc", () =>
        {
            Dictionary<LorId, PassiveDesc> passiveDescDict = Singleton<PassiveDescXmlList>.Instance._dictionary;
            if (passiveDescDict == null) throw new Exception("PassiveDescXmlList._dictionary 为空");
            XmlSerializer ser = new(typeof(LOR_XML.PassiveDescRoot));
            ForEachFile("10.PassiveDesc", "PassiveDesc", file =>
            {
                PassiveDescRoot root;
                using (StreamReader sr = new(file))
                    root = (PassiveDescRoot)ser.Deserialize(sr);
                if (root?.descList == null) return;
                Dictionary<int, (string name, string desc)> map = new();
                foreach (PassiveDesc d in root.descList)
                {
                    if (d == null) continue;
                    d.workshopID = PackageId;
                    passiveDescDict[d.ID] = d;
                    map[d._id] = (d.name, d.desc);
                }

                foreach (PassiveXmlInfo passive in Singleton<PassiveXmlList>.Instance.GetDataAll().FindAll(x => x.id.packageId == PackageId))
                {
                    if (passive == null) continue;
                    if (map.TryGetValue(passive.id.id, out (string name, string desc) v))
                    {
                        passive.name = v.name;
                        passive.desc = v.desc;
                    }
                }
            });
        });
    }

    #endregion

    #region 美术资源读取

    public static readonly Dictionary<string, Sprite> ArtWorks = new();

    private static void InitializeArtWorks(DirectoryInfo dir)
    {
        if (dir == null || !dir.Exists) return;
        foreach (var sub in dir.GetDirectories()) InitializeArtWorks(sub);
        foreach (var fileInfo in dir.GetFiles())
        {
            if (fileInfo.Name == ".gitkeep") continue;
            Texture2D texture2D = new Texture2D(2, 2);
            texture2D.LoadImage(File.ReadAllBytes(fileInfo.FullName));
            Sprite value = Sprite.Create(texture2D, new Rect(0f, 0f, texture2D.width, texture2D.height), new Vector2(0f, 0f));
            string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(fileInfo.FullName);
            ArtWorks[fileNameWithoutExtension] = value;
        }
    }

    #endregion

    #region 资产包读取

    public static readonly Dictionary<string, AssetBundle> assetBundles = new();

    private static void AddAssets(DirectoryInfo dir)
    {
        if (dir == null || !dir.Exists) return;
        foreach (var sub in dir.GetDirectories()) AddAssets(sub);
        foreach (var fileInfo in dir.GetFiles())
        {
            if (fileInfo.Name == ".gitkeep") continue;
            var ext = fileInfo.Extension.ToLowerInvariant();
            if (ext == ".manifest" || ext == ".meta") continue;
            var ab = AssetBundle.LoadFromFile(fileInfo.FullName);
            if (ab == null) continue;
            string key = Path.GetFileNameWithoutExtension(fileInfo.Name);
            assetBundles[key] = ab;
        }
    }

    #endregion

    #region 音频读取

    public static readonly Dictionary<string, AudioClip> audioClips = new(StringComparer.OrdinalIgnoreCase);

    private static void AddAudioClips(DirectoryInfo dir)
    {
        if (dir == null || !dir.Exists) return;
        foreach (var sub in dir.GetDirectories()) AddAudioClips(sub);
        foreach (var f in dir.GetFiles())
        {
            string ext = f.Extension.ToLowerInvariant();
            if (ext != ".wav" && ext != ".mp3") continue;

            try
            {
                string key = Path.GetFileNameWithoutExtension(f.Name);
                AudioClip clip = LoadAudioClip(f.FullName, ext == ".mp3");
                if (clip != null) audioClips[key] = clip;
            }
            catch (Exception e)
            {
                LogError($"音频加载/{f.Name}", e);
            }
        }
    }

    private static AudioClip LoadAudioClip(string path, bool mp3)
    {
        using WaveStream reader = mp3 ? new Mp3FileReader(path) : new WaveFileReader(path);
        var provider = reader.ToSampleProvider();
        int channels = provider.WaveFormat.Channels;
        int sampleCount = checked((int)(reader.Length / reader.WaveFormat.BlockAlign * channels));
        var samples = new float[sampleCount];
        int read = 0;
        while (read < samples.Length)
        {
            int count = provider.Read(samples, read, samples.Length - read);
            if (count == 0) break;
            read += count;
        }

        int frames = read / channels;
        if (frames == 0) return null;

        Array.Resize(ref samples, frames * channels);
        var clip = AudioClip.Create(Path.GetFileNameWithoutExtension(path), frames, channels, provider.WaveFormat.SampleRate, stream: false);
        clip.SetData(samples, 0);
        return clip;
    }

    #endregion

    #region 骰子特效注册

    internal static readonly Dictionary<string, Type> DiceEffects = new();

    private static void AddDiceEffect()
    {
        const string prefix = "DiceAttackEffect_";
        foreach (Type type in Assembly.GetTypes())
        {
            if (type.IsAbstract || type.ContainsGenericParameters || !type.IsSubclassOf(typeof(DiceAttackEffect))) continue;
            if (!type.Name.StartsWith(prefix, StringComparison.Ordinal)) continue;

            DiceEffects.Add(type.Name.Substring(prefix.Length), type);
        }
    }

    #endregion
}
