"""Switch the installed Director prefab labels. Run with --help for usage."""
import argparse
import os
from pathlib import Path
import re
import tempfile
import xml.etree.ElementTree as ET


# Source label: (English, Japanese). Keep binding expressions unchanged.
LABELS = {
    "项目": ("Project", "企画"),
    "布局": ("Layout", "配置"),
    "环境": ("World", "環境"),
    "人物": ("Actors", "人物"),
    "布阵": ("Forces", "布陣"),
    "路线": ("Paths", "経路"),
    "镜头": ("Shots", "カメラ"),
    "录制": ("Record", "録画"),
    "返回游戏": ("Back to game", "ゲームに戻る"),
    "暂停场景": ("Pause", "一時停止"),
    "继续场景": ("Resume", "再開"),
    "选择": ("Select", "選択"),
    "移动 W": ("Move W", "移動 W"),
    "旋转 E": ("Turn E", "回転 E"),
    "聚焦 F": ("Focus F", "注視 F"),
    "撤销变换": ("Undo", "元に戻す"),
    "重做变换": ("Redo", "やり直す"),
    "结束镜头预览": ("End preview", "試写終了"),
    "场景对象": ("Scene objects", "シーン内の物体"),
    "资源库": ("Library", "素材集"),
    "场景人物": ("Scene actors", "シーンの人物"),
    "点击场景人物可将其加入列表": ("Click an actor to add them here", "人物をクリックして追加"),
    "已存镜头": ("Saved shots", "保存したカット"),
    "还没有保存的镜头": ("No saved shots", "保存したカットはありません"),
    "人物素材": ("Actor library", "人物素材"),
    "新建人物": ("New actor", "人物作成"),
    "复制所选人物": ("Clone actor", "人物を複製"),
    "动作与路线": ("Actions and paths", "動作と経路"),
    "选择人物动作": ("Pick action", "動作を選択"),
    "选择场景内置路线": ("Pick scene path", "既存の経路を選択"),
    "声音试听": ("Audio preview", "音声試聴"),
    "播放音频": ("Play audio", "再生"),
    "停止音频": ("Stop audio", "停止"),
    "场景信息": ("Scene info", "シーン情報"),
    "环境设置": ("Environment", "環境設定"),
    "应用环境": ("Apply settings", "環境を適用"),
    "重载场景（清除本场编排）": ("Reload scene (clears staging)", "再読込（配置を消去）"),
    "此场景的时间与季节随原游戏。": ("Time and season follow the game.", "時刻と季節はゲームに従います。"),
    "播放动作": ("Play action", "動作を再生"),
    "停止动作": ("Stop action", "動作を停止"),
    "精确调整位置与朝向": ("Exact position and rotation", "位置と向きの微調整"),
    "位置 X": ("Position X", "位置 X"),
    "位置 Y": ("Position Y", "位置 Y"),
    "高度 Z": ("Height Z", "高さ Z"),
    "朝向（度）": ("Yaw (°)", "向き（度）"),
    "应用位置与朝向": ("Apply transform", "位置と向きを適用"),
    "移除所选人物": ("Remove actor", "人物を削除"),
    "部队编组": ("Unit groups", "部隊編成"),
    "添加进攻方": ("Add attackers", "攻撃側を追加"),
    "添加防守方": ("Add defenders", "防衛側を追加"),
    "部署与开战": ("Deployment", "配置と開戦"),
    "放置进攻方": ("Place attackers", "攻撃側を配置"),
    "放置防守方": ("Place defenders", "防衛側を配置"),
    "生成双方": ("Spawn both", "両軍を生成"),
    "清空编组": ("Clear groups", "編成を消去"),
    "开始战斗": ("Start battle", "戦闘開始"),
    "停止战斗": ("Stop battle", "戦闘停止"),
    "清除部队": ("Clear troops", "部隊を消去"),
    "录像镜头": ("Camera shots", "撮影カット"),
    "添加镜头": ("Add shot", "カット追加"),
    "预览已存镜头": ("Preview shot", "試写"),
    "更新所选": ("Update shot", "更新"),
    "绑定当前人物": ("Track actor", "人物を追跡"),
    "画镜头路线": ("Draw shot path", "カメラ経路を描く"),
    "续画": ("Extend", "延長"),
    "撤销末点": ("Undo point", "末点取消"),
    "完成画线": ("Finish", "完了"),
    "取消画线": ("Cancel", "中止"),
    "复制人物路线到镜头": ("Copy actor path to camera", "人物の経路をカメラにコピー"),
    "清空镜头路线": ("Clear camera path", "カメラ経路を消去"),
    "用当前视角更新所选镜头": ("Use current view for shot", "現在の視点でカットを更新"),
    "删除所选镜头": ("Delete shot", "カット削除"),
    "编辑时的观察视角": ("Editor view", "編集時の視点"),
    "应用观察方式": ("Apply view", "視点を適用"),
    "人物路线": ("Actor path", "人物の経路"),
    "画人物路线": ("Draw actor path", "人物経路を描く"),
    "动作片段": ("Clips", "クリップ"),
    "添加行走": ("Add walk", "歩行追加"),
    "添加动作": ("Add action", "動作追加"),
    "时长 −": ("Time −", "時間 −"),
    "时长 +": ("Time +", "時間 +"),
    "终点 −": ("End −", "終点 −"),
    "终点 +": ("End +", "終点 +"),
    "绑定动作": ("Bind action", "動作を指定"),
    "动作循环": ("Loop", "繰り返し"),
    "上移": ("Up", "上へ"),
    "下移": ("Down", "下へ"),
    "删除": ("Delete", "削除"),
    "播放路线": ("Play path", "経路再生"),
    "停止行走": ("Stop walk", "歩行停止"),
    "路线触发设置": ("Path triggers", "経路の開始条件"),
    "将人物路线加入触发计划": ("Schedule actor path", "人物経路を予定に追加"),
    "录制目标": ("Recording target", "録画対象"),
    "去创建镜头": ("Create shot", "カット作成"),
    "立即录制所选镜头": ("Record shot now", "今すぐ録画"),
    "录制会应用当前参数。F9 或 Esc 停止。": ("Uses current settings. F9 or Esc stops.", "現在の設定で録画。F9 か Esc で停止。"),
    "按条件录制": ("Triggers", "条件付き録画"),
    "启动所选镜头计划": ("Arm shot", "録画予約"),
    "保存镜头设置": ("Save shot settings", "設定を保存"),
    "停止计划与录制": ("Stop plan and capture", "予約と録画を停止"),
    "更改视频目录": ("Change folder", "保存先変更"),
    "项目名称": ("Project name", "企画名"),
    "保存项目": ("Save project", "企画を保存"),
    "载入项目": ("Load project", "企画を読込"),
    "清空本场人物与路线草稿": ("Clear actors and draft paths", "人物と経路の下書きを消去"),
    "场景对象栏": ("Objects", "物体一覧"),
    "属性栏": ("Properties", "プロパティ"),
    "导演模式 · 选择场景": ("Director · Choose scene", "監督モード · シーン選択"),
    "场景类型": ("Scene type", "種類"),
    "野外战场": ("Field battle", "野戦"),
    "全部非战斗": ("Noncombat", "非戦闘"),
    "城镇": ("Towns", "都市"),
    "城堡": ("Castles", "城"),
    "村庄": ("Villages", "村"),
    "其他场景": ("Other", "その他"),
    "所选场景": ("Selected scene", "選択中のシーン"),
    "进入设置": ("Entry options", "開始設定"),
    "日常 / 攻城": ("Daily / Siege", "平時／攻城"),
    "1 级": ("Tier 1", "Lv 1"),
    "2 级": ("Tier 2", "Lv 2"),
    "3 级": ("Tier 3", "Lv 3"),
    "输出目录已记住，可随时更改。": ("Folder saved. Change it anytime.", "保存先はいつでも変更できます。"),
    "上一页": ("Prev", "前へ"),
    "下一页": ("Next", "次へ"),
    "进入场景": ("Enter scene", "シーンに入る"),
    "返回": ("Back", "戻る"),
    "选择视频存放位置": ("Choose a video folder", "動画の保存先を選択"),
    "所选镜头输出 MP4；一次录制一个，停止后恢复编辑界面。": ("Record one shot to MP4. Stop to return to editing.", "1 カットずつ MP4 に録画。停止すると編集に戻ります。"),
    "浏览文件夹": ("Browse", "参照"),
    "确认并继续": ("Continue", "次へ進む"),
    "按场景名称搜索": ("Search scenes", "シーン名で検索"),
}
LANGUAGES = ('en', 'ja', 'zh-Hans')
SOURCE = Path(__file__).resolve().parent / 'CodexTools' / 'Source' / 'GUI' / 'Prefabs'
FILES = ('BARGameDirector.xml', 'BARScenePicker.xml')
ATTR = re.compile(r'\b(Text|DefaultSearchText)="([^"\r\n]*)"')


def render(source, language, seen):
    def replace(match):
        key = match[2]
        if key not in LABELS:
            if re.search(r'[\u4e00-\u9fff]', key):
                raise ValueError(f'Untranslated label: {key}')
            return match[0]
        seen.add(key)
        value = key if language == 'zh-Hans' else LABELS[key][LANGUAGES.index(language)]
        if not value.strip() or value.startswith('@'):
            raise ValueError(f'Invalid translation for {key}')
        return f'{match[1]}="{value}"'

    result = ATTR.sub(replace, source)
    ET.fromstring(result)
    return result


def replace_file(path, data):
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as stream:
        temp = Path(stream.name)
        try:
            stream.write(data)
        except OSError:
            stream.close()
            temp.unlink()
            raise
    try:
        os.replace(temp, path)
    finally:
        if temp.exists():
            temp.unlink()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('language', choices=LANGUAGES)
    parser.add_argument('--game', type=Path, help='Bannerlord installation root. Omit to validate only.')
    args = parser.parse_args()
    seen = set()
    changes = []
    for name in FILES:
        source = (SOURCE / name).read_bytes().decode('utf-8')
        variants = {lang: render(source, lang, seen) for lang in LANGUAGES}
        if args.game is None:
            continue
        target = args.game / 'Modules' / 'BannerlordAnimationRender' / 'GUI' / 'Prefabs' / name
        if target.is_symlink() or target.resolve().parent == SOURCE.resolve():
            parser.error(f'Refusing linked file or source directory: {target}')
        original = target.read_bytes()
        current = original.decode('utf-8')
        normalized = current.replace('\r\n', '\n')
        if normalized not in {v.replace('\r\n', '\n') for v in variants.values()}:
            parser.error(f'Unexpected version or custom edits in {target}. No files changed.')
        updated = variants[args.language].replace('\r\n', '\n')
        if '\r\n' in current:
            updated = updated.replace('\n', '\r\n')
        if updated != current:
            changes.append((target, original, updated.encode('utf-8')))
    if seen != set(LABELS):
        parser.error(f'Unused labels: {set(LABELS) - seen}')
    print(f'Validated {len(seen)} labels in {len(FILES)} prefabs for all languages.')
    if args.game is None:
        print('Check only. Use --game with the game path to apply.')
        return
    done = []
    try:
        for target, original, updated in changes:
            if target.read_bytes() != original:
                raise RuntimeError(f'File changed during localization: {target}')
            replace_file(target, updated)
            done.append((target, original))
    except (OSError, RuntimeError):
        for target, original in reversed(done):
            replace_file(target, original)
        raise
    print(f'{args.language}: updated {len(done)} file(s). Restart the game.')


if __name__ == '__main__':
    main()
