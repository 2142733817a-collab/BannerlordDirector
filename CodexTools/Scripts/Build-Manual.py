"""Build the Chinese operator guide from the same storyboard as the game.

Requires ReportLab and the Windows DengXian family. No game art is bundled.
"""
import json
import math
import re
import xml.etree.ElementTree as ET
from pathlib import Path
from reportlab.pdfgen.canvas import Canvas
from reportlab.lib.colors import HexColor
from reportlab.lib.pagesizes import landscape, A4
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "Source"
VERSION = ET.parse(SOURCE / "SubModule.xml").find("Version").get("value")
assert VERSION == "v0.9.4", "Check captions and timings before issuing the next guide."
take = json.loads((SOURCE / "Presets/SeaRaid.json").read_text(encoding="utf-8-sig"))
assert [x["Seconds"] for x in take["Shots"]] == [7, 8, 15] and take["ChargeAt"] == 8
assert take["BrokenWall"] == "right" and take["WallLevel"] == 1
assert all(sum(g["Count"] for g in take[k]["Troops"]) == 16 for k in ("Attackers", "Defenders"))

OUTPUT = ROOT / "output/pdf" / ("骑砍2导演模式使用手册-" + VERSION + ".pdf")
OUTPUT.parent.mkdir(parents=True, exist_ok=True)
for name, filename in (("Body", "Deng.ttf"), ("Bold", "Dengb.ttf")):
    pdfmetrics.registerFont(TTFont(name, "C:/Windows/Fonts/" + filename))
W, H = landscape(A4)
L, R = 44, W - 44
paper, ink, slate = "#FAF8F1", "#162E39", "#405D66"
quiet, rule, cream = "#55696A", "#C3D0CC", "#EBEEE6"
sea, rust, gold = "#136A6A", "#A84627", "#EFBC68"
white, foam = "#FFFFFF", "#DBE9E5"
nav = ["预设开拍", "界面导览", "移动取景", "人物与路线", "手动镜头", "布阵与导入", "保存与录制", "常见问题"]
c = Canvas(str(OUTPUT), pagesize=(W, H), pageCompression=1, invariant=0)
c.setTitle("骑砍 2 导演模式 | 中文操作手册 " + VERSION)
c.setAuthor("Bannerlord Director")
c.setCreator("Bannerlord Director | Guide Builder")
c.setSubject("海寇入侵斯特吉亚 · 预设拍摄与自由编辑")
c.setViewerPreference("DisplayDocTitle", "true")
page_no = 0
ink_boxes = []
all_strings = []
def text(x, y, value, size=13, color=ink, bold=False, align="left", maxw=None):
    value = str(value)
    fn = "Bold" if bold else "Body"
    width = pdfmetrics.stringWidth(value, fn, size)
    if maxw is not None and width > maxw + .01:
        raise ValueError((page_no, value, width, maxw))
    if align == "right": x -= width
    if align == "center": x -= width / 2
    assert x > 1 and x+width < W-1 and y > 1 and y+size < H-1, (page_no, x,y,value)
    for letter in value:
        if ord(letter) not in pdfmetrics.getFont(fn).face.charWidths:
            raise ValueError(("missing glyph", letter, value))
    box = (x, y, x + width, y + size, value)
    for bx, by, br, bb, label in ink_boxes:
        if min(br, box[2])-max(bx, x) > 1 and min(bb, box[3])-max(by, y) > 1:
            raise ValueError(("overlap", page_no, value, label))
    ink_boxes.append(box)
    all_strings.append(value)
    c.setFont(fn, size); c.setFillColor(HexColor(color))
    c.drawString(x, H - y - size*.84, value)
    return width

def para(x, y, value, width, size=13, color=slate, leading=20, lines=3, bold=False):
    fn = "Bold" if bold else "Body"
    def measure(s): return pdfmetrics.stringWidth(s, fn, size)
    output = []
    for paragraph in value.split("\n"):
        part = ""
        for word in re.findall(r"「[^」]+」|[0-9]+ (?:秒|人|个)|[A-Za-z0-9_./\\+\-]+|.", paragraph):
            if measure(part + word) > width and part:
                carry = ""
                while part and (part[-1] in "“《（「" or (word in "。，、）”》」！？" and not carry)):
                    carry = part[-1]+carry
                    part = part[:-1]
                output.append(part.rstrip())
                part = carry + word.lstrip()
            else:
                part += word
        output.append(part)
    if len(output) > lines: raise ValueError((page_no, output, "max lines", lines))
    for i, piece in enumerate(output): text(x, y+i*leading, piece, size, color, bold, maxw=width)
    return y + len(output)*leading

def rect(x, y, w, h, color, radius=0):
    c.setFillColor(HexColor(color))
    c.roundRect(x, H-y-h, w, h, radius, stroke=0, fill=1)

def line(x, y, x2, y2, color=rule, thick=.8):
    c.setStrokeColor(HexColor(color)); c.setLineWidth(thick)
    c.line(x,H-y,x2,H-y2)

def dot(x,y,r,color):
    c.setFillColor(HexColor(color)); c.circle(x,H-y,r,stroke=0,fill=1)

def goto(n, x,y,w,h):
    c.linkRect("第 %d 页 %s" % (n,nav[n-1]),"p%d"%n,(x,H-y-h,x+w,H-y),relative=0,thickness=0)

def start(title, sub):
    global page_no
    ink_boxes.clear()
    page_no += 1
    c.bookmarkPage("p%d"%page_no)
    c.addOutlineEntry("%02d   %s"%(page_no,title), "p%d"%page_no)
    rect(0,0,W,H,paper)
    rect(0,0,W,6,ink)
    for i in range(3): rect(L+i*8,26,5,10,sea if i==2 else rust)
    text(L+34,24,"骑砍 2    /    导演模式操作手册",12,ink,True)
    text(R,24,VERSION+"     /     "+nav[page_no-1]+"     /     %02d  ·  %02d"%(page_no,len(nav)),11,quiet,True,"right")
    line(L,49,R,49)
    text(L,66,title,29,ink,True,maxw=R-L)
    text(L,108,sub,14,slate,maxw=R-L)
    line(L,539,R,539)
    stride=(R-L)/len(nav)
    for i, label in enumerate(nav,1):
        x=L+(i-1)*stride
        if i == page_no: rect(x,538,stride-12,3,sea)
        text(x,556,"%02d  "%i+label,10.8,sea if i==page_no else quiet,i==page_no,maxw=stride-5)
        goto(i,x-1,548,stride-3,26)
def done(): c.showPage()

def step(x,y,n,title,detail,width=354,lines=2,sz=13):
    text(x,y+1,"%02d"%n,15,rust,True)
    text(x+35,y,title,16,ink,True,maxw=width-35)
    para(x+35,y+25,detail,width-35,sz,leading=19,lines=lines)
def side_title(x,y,title,w=355):
    text(x,y,title,17,sea,True,maxw=w)
    line(x,y+27,x+w,y+27,sea,1)
def note(title, detail):
    rect(L,469,R-L,54,cream)
    rect(L,469,4,54,sea)
    text(L+17,486,title,14,sea,True,maxw=135)
    para(L+161,486,detail,R-L-175,12.7,ink,19,lines=1)
def segment(x,y,w,title,body,limit=2):
    text(x,y,title,15.5,ink,True,maxw=w)
    para(x,y+24,body,w,13,slate,19,lines=limit)
def table(x,y,width,values,key=128,row=51):
    for i,(command,effect) in enumerate(values):
        top = y+i*row
        if i: line(x,top-8,x+width,top-8)
        text(x,top,command,13.2,sea,True,maxw=key-8)
        para(x+key,top,effect,width-key,12.8,slate,17,lines=2 if row>=44 else 1)

# 01 - Start with the task most users come here to complete.
start("第一次拍摄，直接用预设", "海寇入侵斯特吉亚   /   30 秒自动切镜，使用原版场景、人物和游戏声音。")
step(L,154,1,"主菜单点「导演模式」","首次打开时点「浏览文件夹」，选本地视频目录，再点「确认并继续」。",365)
step(L,233,2,"点「海寇入侵斯特吉亚」","确认一级城墙右侧破损，双方各 16 人。\n点「进入拍摄」，等待人物入场。",365)
step(L,312,3,"看到「双方已就位」再点录制","点「录制 30 秒」后面板会隐藏。保持游戏在前台，等待录制自动结束。",365)
step(L,391,4,"查看保存结果","「有声视频已保存」表示成片已生成。想再拍一次，先点「重新布阵」。",365)
x=437
rect(x,149,R-x,304,ink)
text(x+22,167,"分镜时间表",18,white,True)
text(R-21,171,"1080p   /   30 帧每秒",11.5,foam,True,"right")
for i,(start_time,heading,detail) in enumerate([
    ("00 秒","远景","从城外看城墙、缺口和两队阵形。"),
    ("07 秒","跟拍","转到海寇身后。第 8 秒下达冲锋指令。"),
    ("15 秒","近景","跟住前排人物，接近守军后拍交战。"),
    ("30 秒","收尾","结束采集，等待保存完成再离开。")]):
    y=208+i*60
    if i<3: line(x+28,y+9,x+28,y+69,"#739295",1.1)
    dot(x+28,y+9,4.4,gold)
    text(x+44,y+1,start_time,13,gold,True)
    text(x+103,y,heading,14.2,white,True)
    text(x+44,y+23,detail,12.3,foam,maxw=R-x-57)
note("提前结束","按 F9 或 Esc。等画面回到编辑状态并看到保存结果，再去视频目录找 MP4。")
done()

# 02 - A labelled orientation diagram, intentionally not a game screenshot.
start("先选拍摄方式，再看右侧提示","使用预设可以直接开拍。想自己安排演员、路线和机位，从「自由选景」进入。")
side_title(L,150,"首页有三个入口",294)
segment(L,194,293,"海寇入侵斯特吉亚","分镜、阵容和声音都已设好。进入场景后，等双方就位即可录制。")
segment(L,270,293,"自由选景","左边选类型，中间选地图，右边确认设置。最后点「进入场景」。")
segment(L,346,293,"导入预设","选本地 JSON，点「进入拍摄」。\n导入方法见第 6 页。")
goto(6,L,346,293,69)
x=365
text(x,151,"自由编辑布局示意",16,ink,True)
text(R,154,"区域随任务变化",11.4,quiet,False,"right")
rect(x,184,R-x,216,ink)
rect(x+10,194,R-x-20,31,slate)
text(x+21,203,"项目    布局      放人物      画路线      设镜头      录制",12.2,white,True,maxw=R-x-40)
rect(x+10,235,86,154,foam)
rect(R-122,235,112,154,"#F1E1C9")
text(x+23,251,"左侧列表",12.6,ink,True)
text(x+23,283,"自选人物",11.8,slate)
text(x+23,307,"手动镜头",11.8,slate)
text(x+23,358,"按需显示",11.8,sea,True)
text(R-110,251,"右侧工具",12.6,ink,True)
text(R-110,283,"当前任务",11.8,slate)
text(R-110,307,"下一步提示",11.8,slate)
rect(R-110,331,88,32,rust)
text(R-66,340,"可用操作",12.4,white,True,"center")
cx=(x+96+R-122)/2
for sx in (-1,1):
    for sy in (-1,1):
        xx,yy=cx+sx*73,311+sy*53
        line(xx,yy,xx-sx*16,yy,foam,1.5);line(xx,yy,xx,yy-sy*14,foam,1.5)
text(cx,291,"中间视口",16,white,True,"center")
text(cx,321,"选人、放置、取景",11.7,foam,False,"center")
para(x,413,"空列表会自动收起。要找动作或声音，点「素材库」或左侧的「素材」。",R-x,12.8,slate,18,2)
note("从预设改为手动","点「自由编辑」或「手动录制」。要回到整段短片，点顶部「返回预设」。")
done()

# 03 - Camera gestures and scope.
start("自由取景与镜头视野","把鼠标移到场景中，再按住右键。输入框或弹窗获得焦点时，场景快捷键会暂停。")
side_title(L,151,"视口手势",386)
table(L,195,386,[
    ("右键拖动","转动视角。配合 W、A、S、D 前后左右飞行。"),
    ("右键 + E / Q","E 升高，Q 降低。按 Shift 加速，松开恢复。"),
    ("Alt + 右键","围绕选中人物转动。先选演员，再拖动鼠标。"),
    ("Alt + 中键","拖动平移。Alt + 滚轮可前后移动相机。"),
    ("Ctrl + 滚轮","调整飞行速度。Ctrl + 中键重置为 1 倍。")],120,53)
x=465
rect(x,150,R-x,170,ink)
text(x+18,166,"同一机位的视野示意",14,white,True)
ox,oy=x+35,248
for fov,col in ((65,foam),(46,gold)):
    span=math.tan(math.radians(fov*.5))*89
    for sign in (-1,1): line(ox,oy,ox+89,oy+sign*span,col,1.8)
    line(ox+89,oy-span,ox+89,oy+span,col,1)
dot(ox,oy,4.5,white)
text(x+153,201,"65°   自由编辑",13,foam,True)
text(x+153,235,"46°   预设开场",13,gold,True)
text(x+153,270,"角度越小，画面越近",11.8,white)
segment(x,339,R-x,"回到编辑视角","预览时按 Esc。录制结束后自动恢复。手动镜头默认视野为 60°，可在「名称与精确机位」里改。",3)
note("快速找回人物","在场景或左栏选人，按 F 聚焦。按 H 隐藏辅助线，再按一次恢复。")
done()

# 04 - One real actor path, with a separate note about a camera path.
start("放一个演员，让他沿路线行走","第一次试拍先画一条短路线。画好后还要添加行走片段，再点播放。")
side_title(L,150,"先把人物放到地面",354)
step(L,194,1,"放人物 → 新建人物","选「全部人物」或「士兵」等分类，点一个模板，等右侧预览出现。")
step(L,270,2,"捏脸和装备可以跳过","需要时再调年龄、外观和装备。点「到场景放置」，左键点击可走的地面。")
step(L,346,3,"选中刚放下的演员","按 T 移动、R 旋转，拖动坐标轴或圆环。按 V 回到选择。Ctrl + Z 撤销变换。",354,3)
x=436
side_title(x,150,"让当前人物走过四个点",R-x)
points=[(x+26,238),(x+118,205),(x+205,233),(R-30,202)]
for (a,b),(d,e) in zip(points,points[1:]): line(a,b,d,e,sea,2.1)
for i,(a,b) in enumerate(points,1):
    dot(a,b,13,sea if i<4 else rust)
    text(a,b-6.3,i,12,white,True,"center")
segment(x,268,R-x,"画路线 → 开始画路线","左键依次点四处地面。空格或 Enter 完成，Backspace 撤销末点，Esc 取消本次绘制。",3)
segment(x,351,R-x,"添加行走 → 播放路线","想让演员停下来做动作，展开「编辑动作片段」。选中片段后可以改时长、终点或顺序。",3)
note("画了线却没动","先确认有选中人物和行走片段，并检查场景是否暂停。换页会隐藏已画好的路线，草稿仍保留。")
done()

# 05 - Differentiate recording a selected slot from saving the editor pose.
start("手动拍一个 5 秒镜头","可以只拍风景。镜头页负责取景和保存机位，录制页负责时长、画质和声音。")
step(L,154,1,"右键取景，打开「设镜头」","用「固定镜头」，点「保存当前机位」。\n新机位会自动选中。",366)
step(L,231,2,"点「预览所选镜头」","按 Esc 回到编辑。调整构图后，点「按当前视角更新机位」覆盖原机位。",366,3)
step(L,330,3,"点「去录制」","展开「画质与录制时长」，先用 1280x720、30 帧每秒、5 秒。按需打开游戏声音。",366)
step(L,407,4,"点「立即录制所选镜头」","等待录制结束和 MP4 保存完成。",366)
x=447
side_title(x,150,"其他取景方式",R-x)
segment(x,193,R-x,"跟拍一个人","点镜头类型切到第一人称或第三人称跟随。选人后点「绑定当前人物」。第三人称可调距离。",3)
segment(x,289,R-x,"沿镜头路线移动","切到「路线镜头」，点「画镜头路线」并加点，空格完成。也可复制已有的人物路线。",3)
segment(x,380,R-x,"保存参数或新机位","展开「名称与精确机位」改视野角度、位置或注视点。改已有镜头时点「保存镜头参数」。",3)
note("怕覆盖旧机位","用「另存为新机位」。可存 8 个手动镜头，每次只录所选的一个。")
done()

# 06 - Deployment and the safe portable JSON workflow.
start("自己布阵，或导入一套短片","想拍整段自动切镜的短片，优先使用预设。想试不同兵种、位置和人数，进入自由编辑。")
side_title(L,150,"自由选景中的「布阵」",360)
step(L,193,1,"选支持布阵的地图","选「野外战场」，或选带城墙的城堡，点「切换日常 / 攻城」并确认当前是攻城场景。",360,3)
step(L,284,2,"给双方各选一支部队","选兵种、填人数，分别点「添加进攻方」和「添加防守方」。点击编组可切换策略。",360,3)
step(L,375,3,"定位后点「生成双方」","依次定位进攻方和防守方，分别点可行走的地面。等双方人数出现，再点「开始战斗」试演。",360,3)
x=442
side_title(x,150,"从首页点「导入预设」",R-x)
segment(x,193,R-x,"用上次拍摄的文件","在视频目录的 BAR_ 子文件夹里选 preset.json。另一个 camera_0.json 用来记录采集结果。",3)
segment(x,280,R-x,"确认短片后点「进入拍摄」","先核对地图、城墙、人数和时长。若只想保留地图，点「改为自由编辑」，再选攻城和墙级。",3)
segment(x,371,R-x,"复制一份再改","选本地 UTF-8 JSON，最大 16 KB。可先改人数或分镜时长。换地图时需要重新设置坐标。",3)
note("试演与开拍","要拍开战过程，先设好机位，再开战并立即录制。预设会在开拍后自动下令。")
done()

# 07 - Recording plans, output and persistence.
start("项目、录制计划和视频各存什么","项目用于继续编辑，预设用于重复拍摄，MP4 用于播放。三个文件各有用途。")
x=438
side_title(L,151,"保留编排与查找成片",358)
segment(L,193,358,"保存项目","打开「项目」，填写项目名称，点「保存项目」。Ctrl + S 或 Alt + 2 可快速保存。",3)
segment(L,270,358,"载入项目","回到同一张地图，在「项目」里填原来的名称，再点「载入项目」。载入后可先预览。",3)
segment(L,348,358,"找视频","进入视频目录，按保存时间查找 BAR_ 开头的文件夹。文件名包含镜头编号和名称。更改视频位置后，原视频仍在原目录。",4)
side_title(x,151,"需要同步动作时才用计划",R-x)
step(x,193,1,"在「画路线」里准备人物","已有片段后展开「设置路线触发条件」。第一次可选「统一启动」，点「加入路线计划」。",R-x,3)
step(x,281,2,"选机位，进入「录制」","展开「设置录制触发条件」，选「统一启动」，再点「启动录制计划」。人物与机位共用计时起点。",R-x,3)
step(x,377,3,"如果选了「手动启动」","等待阶段点「现在开始录制」。想改触发条件，先点「停止计划与录制」。",R-x,3)
note("保存位置","编排默认在文档的 Mount and Blade II Bannerlord/AnimationDirector/Plans 目录。")
done()

# 08 - Troubleshooting and handoff.
start("遇到问题，先看这里","在已有单人场景，可按 Esc 选择「导演模式」，或按默认快捷键 F10 打开面板。")
items=[
    ("打开后只有预设面板","这是短片模式。点「自由编辑」打开工具栏。空场景会隐藏左栏，点「素材库」可找动作和声音。"),
    ("看不到想用的按钮","先选人或选机位，查看右侧的下一步提示。点顶部任务名可展开右栏，也可以到「布局」恢复默认布局。"),
    ("视角像一直按着 Shift","预览时按 Esc 回到编辑。独立场景自由视角为 65°。机位另有视野设置。Shift 只加快飞行。"),
    ("预设双方没有动","就位时双方待命，录制第 8 秒才开始冲锋。拍完查看命中提示。若没有靠近，点「重新布阵」重试。"),
    ("录像没声音或没找到文件","检查保存结果和位置。手动镜头先打开游戏声音。录制时若游戏没有可用音轨，仍可能保存无声视频。"),
    ("按键没反应或要退出","先点击视口空白处退出输入框。Esc 会先退出弹窗、工具或预览。已有单人任务可按 F10 再打开面板。")
]
for i,(heading,desc) in enumerate(items):
    x=L+(i%2)*397
    y=153+(i//2)*105
    line(x,y,x+356,y,rule,1)
    text(x,y+13,heading,15,ink,True,maxw=355)
    para(x,y+39,desc,355,12.8,slate,18,3)
note("需要反馈时","保留界面截图、分辨率、界面缩放和本次录制目录里的 JSON 与日志，方便定位。")
done()
assert page_no == len(nav)
c.save()
print(OUTPUT)
