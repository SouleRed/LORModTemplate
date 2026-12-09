using LOR_DiceSystem;
using LOR_XML;
using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using System.Xml.Serialization;

namespace TESTMod;

internal static class ModLocalization
{
    private static string LocalizeRoot => Path.Combine(ModInitializer.AssemblyDirectory, "Localize");

    internal static void LoadFormation()
    {
        string file = Path.Combine(LocalizeRoot, "FormationInfo.txt");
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

    internal static void Load()
    {
        string packageId = ModInitializer.PackageId;
        string language = TextDataModel.CurrentLanguage;
        string langRoot = Path.Combine(LocalizeRoot, language);

        void Run(string step, Action action)
        {
            try { action(); }
            catch (Exception ex) { ModInitializer.LogError($"Localization/{step}", ex); }
        }

        void ForEachFile(string step, string dir, Action<string> perFile)
        {
            if (language != "cn") ReadDirectory(Path.Combine(LocalizeRoot, "cn", Path.GetFileName(dir)));
            ReadDirectory(dir);

            void ReadDirectory(string directory)
            {
                if (!Directory.Exists(directory)) return;
                string[] files = Directory.GetFiles(directory, "*.xml");
                Array.Sort(files, StringComparer.Ordinal);
                foreach (string file in files)
                {
                    Run($"{step}/{Path.GetFileName(file)}", () => perFile(file));
                }
            }
        }

        // --- 1. BattleEffectTexts ---
        Run("1.EffectTexts", () =>
        {
            BattleEffectTextsXmlList inst = Singleton<BattleEffectTextsXmlList>.Instance;
            Dictionary<string, BattleEffectText> effectDict = inst._dictionary;
            if (effectDict == null) throw new Exception("BattleEffectTextsXmlList._dictionary 为空");

            string dir = Path.Combine(langRoot, "EffectTexts");
            XmlSerializer ser = new XmlSerializer(typeof(BattleEffectTextRoot));

            ForEachFile("1.EffectTexts", dir, file =>
            {
                using (StreamReader sr = new StreamReader(file))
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
            Dictionary<string, BattleCardAbilityDesc> missing = new Dictionary<string, BattleCardAbilityDesc>();
            string dir = Path.Combine(langRoot, "BattleCardAbilities");
            XmlSerializer ser = new XmlSerializer(typeof(LOR_XML.BattleCardAbilityDescRoot));

            ForEachFile("2.BattleCardAbilities", dir, file =>
            {
                using (StreamReader sr = new StreamReader(file))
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
            if (missing.Count > 0) inst.AddByMode(packageId, missing);
        });

        // --- 3. BattleDialogues ---
        Run("3.BattleDialogues", () =>
        {
            BattleDialogXmlList inst = Singleton<BattleDialogXmlList>.Instance;
            Dictionary<string, LOR_XML.BattleDialogRoot> dialogDict = inst._dictionary;
            if (dialogDict == null) throw new Exception("BattleDialogXmlList._dictionary 为空");

            string dir = Path.Combine(langRoot, "BattleDialogues");
            XmlSerializer ser = new XmlSerializer(typeof(LOR_XML.BattleDialogRoot));

            ForEachFile("3.BattleDialogues", dir, file =>
            {
                using (StreamReader sr = new StreamReader(file))
                {
                    BattleDialogRoot root = (LOR_XML.BattleDialogRoot)ser.Deserialize(sr);
                    if (root == null || string.IsNullOrEmpty(root.groupName)) return;
                    dialogDict[root.groupName] = root; // 覆盖写
                }
            });
        });

        // --- 4. Etc ---
        Run("4.Etc", () =>
        {
            string dir = Path.Combine(langRoot, "etc");
            ForEachFile("4.Etc", dir, file =>
            {
                XmlDocument xml = new XmlDocument();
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

            string dir = Path.Combine(langRoot, "BattlesCards");
            XmlSerializer ser = new XmlSerializer(typeof(BattleCardDescRoot));

            ForEachFile("5.BattlesCards", dir, file =>
            {
                BattleCardDescRoot root;
                using (StreamReader sr = new StreamReader(file)) root = (BattleCardDescRoot)ser.Deserialize(sr);

                if (root?.cardDescList == null) return;

                foreach (BattleCardDesc description in root.cardDescList)
                {
                    if (description == null) continue;
                    var id = new LorId(packageId, description.cardID);
                    cardDescDict[id] = description;
                    var card = ItemXmlDataList.instance.GetCardItem(id, errNull: true);
                    if (card != null) card.workshopName = description.cardName;
                }
            });
        });

        // --- 6. CharactersName ---
        Run("6.CharactersName", () =>
        {
            string dir = Path.Combine(langRoot, "CharactersName");
            XmlSerializer ser = new XmlSerializer(typeof(CharactersNameRoot));

            // Workshop 敌人列表（避免重复取）
            Dictionary<string, List<EnemyUnitClassInfo>> allWorkshop = Singleton<EnemyUnitClassInfoList>.Instance.GetAllWorkshopData();
            if (allWorkshop == null || !allWorkshop.TryGetValue(packageId, out List<EnemyUnitClassInfo> enemies)) return;

            ForEachFile("6.CharactersName", dir, file =>
            {
                CharactersNameRoot root;
                using (StreamReader sr = new StreamReader(file)) root = (CharactersNameRoot)ser.Deserialize(sr);

                if (root?.nameList == null) return;

                Dictionary<int, string> nameById = new Dictionary<int, string>();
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

            string dir = Path.Combine(langRoot, "Books");
            XmlSerializer ser = new XmlSerializer(typeof(BookDescRoot));

            ForEachFile("7.Books", dir, file =>
            {
                BookDescRoot root;
                using (StreamReader sr = new StreamReader(file)) root = (BookDescRoot)ser.Deserialize(sr);

                if (root?.bookDescList == null) return;

                if (!bookDescDict.TryGetValue(packageId, out var stored))
                {
                    stored = new List<BookDesc>();
                    bookDescDict.Add(packageId, stored);
                }

                foreach (BookDesc description in root.bookDescList)
                {
                    if (description == null) continue;
                    int index = stored.FindIndex(existing => existing != null && existing.bookID == description.bookID);
                    if (index >= 0) stored[index] = description;
                    else stored.Add(description);

                    var book = Singleton<BookXmlList>.Instance.GetData(new LorId(packageId, description.bookID));
                    if (!book.isError) book.InnerName = description.bookName;
                }
            });
        });

        // --- 8. DropBooks ---
        Run("8.DropBooks", () =>
        {
            string dir = Path.Combine(langRoot, "DropBooks");
            XmlSerializer ser = new XmlSerializer(typeof(CharactersNameRoot));

            Dictionary<string, List<DropBookXmlInfo>> wk = Singleton<DropBookXmlList>.Instance.GetAllWorkshopData();
            if (wk == null || !wk.TryGetValue(packageId, out List<DropBookXmlInfo> wkDrops)) return;

            ForEachFile("8.DropBooks", dir, file =>
            {
                CharactersNameRoot root;
                using (StreamReader sr = new StreamReader(file)) root = (CharactersNameRoot)ser.Deserialize(sr);

                if (root?.nameList == null) return;

                Dictionary<int, string> nameById = new Dictionary<int, string>();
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

                foreach (DropBookXmlInfo drop in Singleton<DropBookXmlList>.Instance.GetList().FindAll(x => x.id.packageId == packageId))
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
            string dir = Path.Combine(langRoot, "StageName");
            XmlSerializer ser = new XmlSerializer(typeof(CharactersNameRoot));

            Dictionary<string, List<StageClassInfo>> wkStages = Singleton<StageClassInfoList>.Instance.GetAllWorkshopData();
            if (wkStages == null || !wkStages.TryGetValue(packageId, out List<StageClassInfo> stages)) return;

            ForEachFile("9.StageName", dir, file =>
            {
                CharactersNameRoot root;
                using (StreamReader sr = new StreamReader(file)) root = (CharactersNameRoot)ser.Deserialize(sr);

                if (root?.nameList == null) return;

                Dictionary<int, string> nameById = new Dictionary<int, string>();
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

            string dir = Path.Combine(langRoot, "PassiveDesc");
            XmlSerializer ser = new XmlSerializer(typeof(LOR_XML.PassiveDescRoot));

            ForEachFile("10.PassiveDesc", dir, file =>
            {
                PassiveDescRoot root;
                using (StreamReader sr = new StreamReader(file)) root = (PassiveDescRoot)ser.Deserialize(sr);

                if (root?.descList == null) return;

                Dictionary<int, (string name, string desc)> map = new Dictionary<int, (string name, string desc)>();
                foreach (PassiveDesc d in root.descList)
                {
                    if (d == null) continue;
                    d.workshopID = packageId;
                    passiveDescDict[d.ID] = d;
                    map[d._id] = (d.name, d.desc);
                }

                foreach (PassiveXmlInfo passive in Singleton<PassiveXmlList>.Instance.GetDataAll().FindAll(x => x.id.packageId == packageId))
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
}
