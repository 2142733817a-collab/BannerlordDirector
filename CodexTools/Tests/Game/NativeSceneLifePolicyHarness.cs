using System;
using BannerlordAnimationRender;

internal static class NativeSceneLifePolicyHarness
{
    private static int _checks;
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        _checks++; Console.WriteLine("PASS: " + name);
    }
    private static void Main()
    {
        Check(GameDirectorNativeSceneLife.IsArena("arena_battania_a", null), "native arena scene uses arena lifecycle");
        Check(GameDirectorNativeSceneLife.IsArena("my_custom_arena", "arena"), "metadata identifies mod arena");
        Check(!GameDirectorNativeSceneLife.IsArena("town_arena_decor", "center"), "ordinary town name does not trigger arena");
        Check(!GameDirectorNativeSceneLife.IsArena(null, null), "missing metadata remains ordinary");
        Check(!GameDirectorNativeSceneLife.IsArena("ARena_custom", null), "resource identifiers remain case sensitive");
        foreach (string tag in new[] { "sp_guard", "sp_guard_castle", "sp_guard_with_spear", "sp_guard_unarmed", "sp_guard_patrol", "sp_guard_patrol_unarmed", "sp_prison_guard" })
            Check(GameDirectorNativeSceneLife.ActivityRole(new[] { tag }) == "guard", "native guard marker " + tag);
        Check(GameDirectorNativeSceneLife.ActivityRole(new[] { "npc_wait", "sp_armorer" }) == "armorer", "armorer activity marker wins generic wait");
        Check(GameDirectorNativeSceneLife.ActivityRole(new[] { "sp_weaponsmith" }) == "weaponsmith", "weaponsmith native marker");
        Check(GameDirectorNativeSceneLife.ActivityRole(new[] { "sp_horse_merchant" }) == "horseMerchant", "horse merchant native template casing");
        Check(GameDirectorNativeSceneLife.ActivityRole(new[] { "sp_shop_seller" }) == "merchant", "shop seller native marker");
        Check(GameDirectorNativeSceneLife.ActivityRole(new[] { "musician" }) == "musician", "musician native marker");
        Check(GameDirectorNativeSceneLife.ActivityRole(new[] { "npc_dancer" }) == "dancer", "dancer native marker");
        Check(GameDirectorNativeSceneLife.ActivityRole(null) == "common", "missing role tags remain common");
        Check(GameDirectorNativeSceneLife.MatchesRole("prison_guard_battania", "guard"), "native guard template matches");
        Check(GameDirectorNativeSceneLife.MatchesRole("weaponsmith_aserai", "weaponsmith"), "native specialist template matches");
        Check(GameDirectorNativeSceneLife.MatchesRole("horseMerchant_empire", "horseMerchant"), "case sensitive horse merchant matches");
        Check(GameDirectorNativeSceneLife.MatchesRole("female_dancer_battania", "dancer"), "female dancer native name matches");
        Check(GameDirectorNativeSceneLife.MatchesRole("townswoman_empire", "common"), "townswoman is common population");
        Check(GameDirectorNativeSceneLife.MatchesRole("villager_sturgia", "common"), "villager is common population");
        Check(!GameDirectorNativeSceneLife.MatchesRole("lord_1_1", "common"), "lords excluded from ambient population");
        Check(!GameDirectorNativeSceneLife.MatchesRole(null, "guard"), "missing character does not match");
        Check(GameDirectorNativeSceneLife.ActionSetSuffix("guard") == "_guard", "guard receives native guard action set");
        Check(GameDirectorNativeSceneLife.ActionSetSuffix("musician") == "_musician", "musician receives native performance set");
        Check(GameDirectorNativeSceneLife.ActionSetSuffix("weaponsmith") == "_villager_artisan", "smith receives artisan idle set");
        Check(GameDirectorNativeSceneLife.ActionSetSuffix("merchant") == "_villager_merchant", "merchant receives merchant idle set");
        Check(GameDirectorNativeSceneLife.ActionSetSuffix(null) == "_villager", "ordinary civilian receives villager animation set");
        Console.WriteLine("Native scene life policy checks: " + _checks);
    }
}
