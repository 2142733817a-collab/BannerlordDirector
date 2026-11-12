using System;
using System.Collections.Generic;
using System.Xml;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.CustomBattle;
using TaleWorlds.ObjectSystem;

namespace BannerlordAnimationRender
{
    internal static class GameDirectorEntryResources
    {
        // Only the independent CustomGame loading completion calls this. Attaching
        // the director to a running campaign never reloads its global XML registry.
        internal static void LoadMissingStandaloneTemplates(Game game, MBGameManager owner)
        {
            EnsureOwned(game, owner);
            // CustomGame already initialized its own basic dependencies. Extend
            // it with singleplayer records only: ignoring inclusion would merge
            // Native/mpitems.xml without its MultiplayerGame crafting pieces.
            foreach (string scope in new[] { "Campaign", "CampaignStoryMode" }) LoadMissing<ItemObject>(game, owner, "Items", scope);
            foreach (string scope in new[] { "Campaign", "CampaignStoryMode" }) LoadMissing<BasicCultureObject>(game, owner, "SPCultures", scope);
            foreach (string scope in new[] { "Campaign", "CampaignStoryMode" }) LoadMissing<MBEquipmentRoster>(game, owner, "EquipmentRosters", scope);
            foreach (string scope in new[] { "Campaign", "CampaignStoryMode" }) LoadMissing<BasicCharacterObject>(game, owner, "NPCCharacters", scope);
        }

        private static void EnsureOwned(Game game, MBGameManager owner)
        {
            if (game == null || owner == null || !ReferenceEquals(Game.Current, game) || !ReferenceEquals(MBGameManager.Current, owner) ||
                !(game.GameType is CustomGame) || Mission.Current != null || GameNetwork.IsMultiplayer)
                throw new InvalidOperationException("Full director templates require an owned standalone CustomGame before its mission.");
        }

        private static void LoadMissing<T>(Game game, MBGameManager owner, string group, string scope) where T : MBObjectBase
        {
            EnsureOwned(game, owner);
            MBObjectManager objects = game.ObjectManager;
            // Official merged active-module XML honors module/XSLT override order.
            // Read campaign XML as BASIC templates inside the owned CustomGame;
            // this does not start a campaign or load Heroes/Clans/Parties. Keep
            // game-type filtering enabled, including for equipment and NPCs.
            XmlDocument merged = MBObjectManager.GetMergedXmlForManaged(group, false, false, scope);
            if (merged == null || merged.DocumentElement == null || merged.DocumentElement.Name != group)
                throw new InvalidOperationException("Merged director resource group unavailable: " + group);
            int retained;
            XmlDocument missing = SelectMissing(merged, id =>
            {
                T existing = objects.GetObject<T>(id);
                // Dependencies can create a presumed, not-yet-initialized object.
                // Such an ID still needs its actual XML record to become ready.
                return existing != null && existing.IsReady;
            }, out retained);
            // LoadXml(bool) means isDevelopment. Existing IDs would be deserialized
            // again, so omit them rather than overwriting/renaming live templates.
            EnsureOwned(game, owner);
            SubModule.Log("Standalone director template group=" + group + "; scope=" + scope + "; new_records=" + retained + "; loading");
            if (typeof(T) == typeof(ItemObject)) ValidateCraftedItems(missing,
                id => { var template = objects.GetObject<CraftingTemplate>(id); return template != null && template.IsReady; },
                id => { var piece = objects.GetObject<CraftingPiece>(id); return piece != null && piece.IsReady; });
            if (retained > 0) objects.LoadXml(missing, false);
            SubModule.Log("Standalone director template group=" + group + "; scope=" + scope + "; new_records=" + retained + "; ready");
        }

        internal static void ValidateCraftedItems(XmlDocument items, Func<string, bool> templateReady, Func<string, bool> pieceReady)
        {
            if (items == null || items.DocumentElement == null || templateReady == null || pieceReady == null)
                throw new ArgumentException("Crafted item dependency validation requires XML and readiness lookups.");
            foreach (XmlNode item in items.DocumentElement.ChildNodes)
            {
                if (item.NodeType != XmlNodeType.Element || item.Name != "CraftedItem") continue;
                string itemId = item.Attributes["id"] == null ? "<unknown>" : item.Attributes["id"].Value;
                string templateId = item.Attributes["crafting_template"] == null ? "" : item.Attributes["crafting_template"].Value;
                if (string.IsNullOrWhiteSpace(templateId) || !templateReady(templateId))
                    throw new InvalidOperationException("武器资源 " + itemId + " 缺少已初始化的锻造模板：" + templateId);
                foreach (XmlNode piece in item.SelectNodes("Pieces/Piece"))
                {
                    string pieceId = piece.Attributes["id"] == null ? "" : piece.Attributes["id"].Value;
                    if (string.IsNullOrWhiteSpace(pieceId) || !pieceReady(pieceId))
                        throw new InvalidOperationException("武器资源 " + itemId + " 缺少已初始化的锻造部件：" + pieceId);
                }
            }
        }

        internal static XmlDocument SelectMissing(XmlDocument merged, Func<string, bool> isLoaded, out int retained)
        {
            if (merged == null || merged.DocumentElement == null || isLoaded == null)
                throw new ArgumentException("A merged resource root and existing-ID predicate are required.");
            var missing = new XmlDocument { XmlResolver = null };
            XmlElement root = (XmlElement)missing.ImportNode(merged.DocumentElement, false);
            missing.AppendChild(root);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            retained = 0;
            foreach (XmlNode node in merged.DocumentElement.ChildNodes)
            {
                if (node.NodeType != XmlNodeType.Element) continue;
                string id = node.Attributes == null || node.Attributes["id"] == null ? null : node.Attributes["id"].Value;
                if (string.IsNullOrWhiteSpace(id)) throw new InvalidOperationException("Merged resource record has no ID.");
                // A duplicate after official merge is not guessed first/last wins.
                if (!ids.Add(id)) throw new InvalidOperationException("Merged resource IDs are not unique: " + id);
                if (isLoaded(id)) continue;
                root.AppendChild(missing.ImportNode(node, true));
                ++retained;
            }
            return missing;
        }
    }
}
