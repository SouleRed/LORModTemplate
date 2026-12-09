using LOR_DiceSystem;
using System;
using System.Globalization;
using System.IO;
using System.Xml;
using UnityEngine;
using Workshop;

namespace TESTMod;

internal static class WorkshopSkins
{
    public static void LoadCustomSkins(string packageId, string modRootPath)
    {
        string skinRoot = Path.Combine(modRootPath, "..", "Resource", "CharacterSkin");
        if (!Directory.Exists(skinRoot)) return;

        foreach (string dir in Directory.GetDirectories(skinRoot))
        {
            string folderName = new DirectoryInfo(dir).Name;
            WorkshopSkinData gameData = Singleton<CustomizingBookSkinLoader>.Instance.GetWorkshopBookSkinData(packageId, folderName);
            if (gameData == null) continue;

            string xmlPath = Path.Combine(dir, "ModInfo.xml");
            if (!File.Exists(xmlPath)) continue;

            try
            {
                XmlDocument xmlDoc = new XmlDocument();
                xmlDoc.Load(xmlPath);
                XmlNode clothNode = xmlDoc.SelectSingleNode("ModInfo")?.SelectSingleNode("ClothInfo");
                if (clothNode == null) continue;

                int injected = 0;
                string clothRoot = Path.Combine(dir, "ClothCustom");
                float GetAttr(XmlNode n, string attr) => float.Parse(n.Attributes[attr].InnerText, CultureInfo.InvariantCulture);

                for (int i = 12; i <= 30; i++)
                {
                    ActionDetail action = (ActionDetail)i;
                    if (action == ActionDetail.Special || action == ActionDetail.Slash2 || action == ActionDetail.Penetrate2 || action == ActionDetail.Hit2) continue;

                    XmlNode node = clothNode.SelectSingleNode(action.ToString()) ?? clothNode.SelectSingleNode("Penetrate");
                    XmlNode pNode = node?.SelectSingleNode("Pivot");
                    XmlNode hNode = node?.SelectSingleNode("Head");
                    if (node == null || pNode == null || hNode == null) continue;

                    string png = Path.Combine(clothRoot, node.Name + ".png");
                    string frontPng = Path.Combine(clothRoot, node.Name + "_front.png");
                    bool headEnabled = true;
                    if (hNode.Attributes["head_enable"] != null) bool.TryParse(hNode.Attributes["head_enable"].InnerText, out headEnabled);
                    gameData.dic[action] = new ClothCustomizeData
                    {
                        spritePath = png,
                        frontSpritePath = frontPng,
                        hasFrontSprite = File.Exists(frontPng),
                        hasFrontSpriteFile = File.Exists(frontPng),
                        hasSpriteFile = File.Exists(png),
                        pivotPos = new Vector2((GetAttr(pNode, "pivot_x") + 512f) / 1024f, (GetAttr(pNode, "pivot_y") + 512f) / 1024f),
                        headPos = new Vector2(GetAttr(hNode, "head_x") / 100f, GetAttr(hNode, "head_y") / 100f),
                        headRotation = GetAttr(hNode, "rotation"),
                        headEnabled = headEnabled,
                        direction = node.SelectSingleNode("Direction")?.InnerText == "Side" ? CharacterMotion.MotionDirection.SideView : CharacterMotion.MotionDirection.FrontView
                    };
                    injected++;
                }

                if (injected > 0) Debug.Log($"[{packageId}][工坊皮肤]<已注入数据：{folderName}，动作数：{injected}>");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{packageId}][工坊皮肤]<{folderName} XML解析错误：{ex.Message}>");
            }
        }
    }
}
