using System;
using System.Collections.Generic;
using System.Linq;

namespace BannerlordAnimationRender
{
    // Marker and equipment contracts are those used by the installed vanilla
    // MissionAudienceHandler/ArenaPracticeFightMissionController. Their campaign
    // controllers cannot run in CustomGame: they dereference CurrentSettlement,
    // MainHero and CampaignMission. This owned-mission adapter uses the same
    // authored positions, spectator animation and practice-weapon resources.
    public static class GameDirectorNativeSceneLife
    {
        public static bool IsArena(string scene, string locationId)
        {
            return string.Equals(locationId, "arena", StringComparison.Ordinal) ||
                (!string.IsNullOrEmpty(scene) && scene.StartsWith("arena_", StringComparison.Ordinal));
        }

        public static string ActivityRole(IEnumerable<string> tags)
        {
            var set = new HashSet<string>(tags ?? new string[0], StringComparer.Ordinal);
            if (set.Any(t => t.StartsWith("sp_guard", StringComparison.Ordinal)) || set.Contains("sp_prison_guard")) return "guard";
            if (set.Contains("sp_weaponsmith")) return "weaponsmith";
            if (set.Contains("sp_armorer")) return "armorer";
            if (set.Contains("npc_barmaid")) return "barmaid";
            if (set.Contains("musician")) return "musician";
            if (set.Contains("npc_dancer")) return "dancer";
            if (set.Contains("sp_horse_merchant")) return "horseMerchant";
            if (set.Contains("sp_merchant") || set.Contains("sp_shop_seller")) return "merchant";
            return "common";
        }

        public static readonly string[] ActivityTags = { "npc_common", "npc_common_limited", "sp_guard", "sp_guard_castle", "sp_guard_with_spear",
            "sp_guard_unarmed", "sp_guard_patrol", "sp_guard_patrol_unarmed", "sp_prison_guard", "sp_weaponsmith", "sp_armorer", "sp_merchant", "sp_shop_seller", "sp_horse_merchant", "npc_barmaid", "musician", "npc_dancer" };

        public static bool MatchesRole(string characterId, string role)
        {
            if (string.IsNullOrEmpty(characterId)) return false;
            if (role == "guard") return characterId.IndexOf("town_guard", StringComparison.Ordinal) >= 0 || characterId.IndexOf("prison_guard", StringComparison.Ordinal) >= 0;
            if (role == "common") return characterId.StartsWith("townsman_", StringComparison.Ordinal) || characterId.StartsWith("townswoman_", StringComparison.Ordinal) || characterId.StartsWith("villager_", StringComparison.Ordinal);
            return characterId.StartsWith(role + "_", StringComparison.Ordinal) || characterId.EndsWith("_" + role, StringComparison.Ordinal) ||
                (role == "dancer" && characterId.IndexOf("female_dancer", StringComparison.Ordinal) >= 0);
        }

        public static string ActionSetSuffix(string role)
        {
            if (role == "guard") return "_guard";
            if (role == "musician") return "_musician";
            if (role == "dancer") return "_dancer";
            if (role == "merchant" || role == "horseMerchant") return "_villager_merchant";
            if (role == "weaponsmith" || role == "armorer") return "_villager_artisan";
            return "_villager";
        }
    }

}
