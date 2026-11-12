using System;
using TaleWorlds.Engine.GauntletUI;

namespace BannerlordAnimationRender
{
    internal static class GameDirectorUiResources
    {
        internal static void LoadRequiredCategory(string name)
        {
            if (UIResourceManager.SpriteData == null || UIResourceManager.ResourceContext == null ||
                UIResourceManager.ResourceDepot == null)
                throw new InvalidOperationException("原版界面资源尚未初始化，请返回主菜单后重试。");

            // The native LoadSpriteCategory dereferences a missing category. Check
            // the actual registry first so failures identify the resource by name.
            var category = UIResourceManager.GetSpriteCategory(name);
            if (category == null)
                throw new InvalidOperationException("缺少原版 UI 资源分类：" + name + "。请检查游戏文件与版本。");
            category.Load(UIResourceManager.ResourceContext, UIResourceManager.ResourceDepot);
        }
    }
}
