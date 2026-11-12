using System;
using BannerlordAnimationRender;
internal static class WallLevelSelectionHarness
{
    private static int passed;
    private static void Check(bool value, string name) { if (!value) throw new Exception(name); passed++; Console.WriteLine("PASS: " + name); }
    private static int Main()
    {
        try {
            var d = new GameDirectorScenarioDescriptor { SceneName="town_a", Kind="town", SupportsWallLevels=true, SupportsSiege=true, WallSceneNames=new[]{"town_1","town_2","town_3"} };
            foreach (bool siege in new[]{false,true}) foreach (int level in new[]{0,1,2,3}) {
                var o = new GameDirectorScenarioOptions { SceneName="town_a", Kind="town", IsSiege=siege, WallLevel=level };
                int effective=level==0?3:level;
                Check(GameDirectorScenarioPolicy.ResolveScene(o,d)=="town_"+effective,"one declared wall resource, siege="+siege+" requested="+level);
                Check(GameDirectorScenarioPolicy.EffectiveWallLevel(o,d)==effective,"initializer level matches resource, siege="+siege+" requested="+level);
                string tags=GameDirectorScenarioPolicy.SceneLevels(o,d);
                Check(tags==(siege?"level_"+effective+" siege":"civilian level_"+effective),"native mode plus one wall tag, siege="+siege+" requested="+level);
                Check(o.WallLevel==level,"default resolution does not mutate saved selection " + siege+"/"+level);
            }
            foreach (string kind in new[]{"battle","scene","village","interior"}) {
                var o=new GameDirectorScenarioOptions { SceneName="map",Kind=kind };
                var info=new GameDirectorScenarioDescriptor { SceneName="map",Kind=kind };
                Check(GameDirectorScenarioPolicy.ResolveScene(o,info)=="map" && GameDirectorScenarioPolicy.SceneLevels(o,info)=="" && GameDirectorScenarioPolicy.EffectiveWallLevel(o,info)==0,"unrelated scene retains authored loading " +kind);
            }
            var defaults=new GameDirectorScenarioOptions { SceneName="town_a",Kind="town" };
            bool rejected=false;
            try { GameDirectorScenarioPolicy.ResolveScene(defaults,new GameDirectorScenarioDescriptor { SceneName="town_a", Kind="town", SupportsWallLevels=true }); }
            catch(ArgumentException) { rejected=true; }
            Check(rejected,"default wall choice fails closed on incomplete variant metadata");
            var snapshot=defaults.Copy(); GameDirectorScenarioPolicy.SceneLevels(defaults,d);
            Check(defaults.SceneName==snapshot.SceneName && defaults.WallLevel==snapshot.WallLevel && defaults.IsSiege==snapshot.IsSiege,"loading policy never rewrites plan identity");
            Console.WriteLine("TOTAL_PASS: "+passed); return 0;
        } catch(Exception e) { Console.Error.WriteLine(e);return 1; }
    }
}
