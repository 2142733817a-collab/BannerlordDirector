// Qt-only offscreen tests. No Native.dll load, OS picker, or game execution.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <QtCore/QCoreApplication>
#include <QtCore/QEvent>
#include <QtCore/QJsonArray>
#include <QtCore/QJsonDocument>
#include <QtCore/QJsonObject>
#include <QtCore/QPointer>
#include <QtGui/QFont>
#include <QtGui/QFontDatabase>
#include <QtGui/QPalette>
#include <QtGui/QPixmap>
#include <QtWidgets/QApplication>
#include <QtWidgets/QComboBox>
#include <QtWidgets/QDialog>
#include <QtWidgets/QLineEdit>
#include <QtWidgets/QMainWindow>
#include <QtWidgets/QMenu>
#include <QtWidgets/QMenuBar>
#include <QtWidgets/QPlainTextEdit>
#include <QtWidgets/QPushButton>
#include <QtWidgets/QSpinBox>
#include <algorithm>
#include <cstdio>
#include <cstdlib>
#include <map>
#include <string>
#include <thread>
#include "../../Source/Native/RenderMenuBridge.h"
#include "../../Source/Native/RenderPanelBridge.h"

namespace {
int checks = 0;
enum class Mode { Normal, TransportFail, Malformed, Unterminated, UnsafeFlag,
    BackendError, FractionalFrames, InvalidCamera, ReentrantShutdown };
Mode mode = Mode::Normal;
std::map<QString, int> requests;
QJsonObject lastRequest;
int saveEffects = 0;
bool shutdownInPicker = false;
bool deleteOwnerInPicker = false;
QMainWindow* ownerToDelete = nullptr;
DWORD mainThread = 0;

void Check(bool condition, const char* name) {
    ++checks;
    if (!condition) { std::fprintf(stderr, "FAILED: %s\n", name); std::exit(1); }
}
void __cdecl Log(const wchar_t*) {}
void __cdecl Open() { BAR_PanelShow(); }
void Pump() {
    QCoreApplication::sendPostedEvents(nullptr, QEvent::MetaCall);
    QCoreApplication::processEvents();
}
void Setup(QMainWindow& owner) {
    owner.menuBar()->setObjectName(QStringLiteral("menuBar"));
    owner.menuBar()->addMenu(QStringLiteral("Help"))->setObjectName(QStringLiteral("menuHelp"));
}
QDialog* Dialog() {
    for (QWidget* widget : QApplication::topLevelWidgets())
        if (widget->objectName() == QStringLiteral("BannerlordAnimationRender.Panel")) return static_cast<QDialog*>(widget);
    return nullptr;
}
template<typename T> T* Control(QDialog* dialog, const char* name) {
    T* item = dialog->findChild<T*>(QLatin1String(name));
    Check(item != nullptr, name); return item;
}
QJsonObject Base() {
    return {{QStringLiteral("ok"), true}, {QStringLiteral("message"), QStringLiteral("file metadata")},
        {QStringLiteral("warnings"), QJsonArray()}, {QStringLiteral("errors"), QJsonArray()},
        {QStringLiteral("native_loaded"), false}, {QStringLiteral("rendered"), false}};
}
QJsonObject Camera(int index, bool usable) {
    return {{QStringLiteral("index"), index}, {QStringLiteral("name"), index ? QStringLiteral("nested") : QStringLiteral("camera_static")},
        {QStringLiteral("position"), QJsonArray{146.226, 125.159, 1.6}},
        {QStringLiteral("rotation_euler"), QJsonArray{1.513, 0.0, 0.0}},
        {QStringLiteral("scale"), QJsonArray{1.0, 1.0, 1.0}},
        {QStringLiteral("is_top_level"), usable}, {QStringLiteral("usable_for_plan"), usable},
        {QStringLiteral("transform_source"), QStringLiteral("saved_xscene")},
        {QStringLiteral("replay_coordinates_verified"), false}};
}
int __cdecl Data(const wchar_t* input, wchar_t* output, int capacity) {
    Check(capacity == 262144 && output != nullptr, "exact fixed response capacity");
    Check(GetCurrentThreadId() == mainThread, "metadata callback on Qt GUI thread");
    const QString text = QString::fromWCharArray(input);
    Check(text.size() + 1 <= 65536, "request bounded with NUL room");
    const auto document = QJsonDocument::fromJson(text.toUtf8());
    Check(document.isObject(), "request valid JSON");
    lastRequest = document.object();
    const QString action = lastRequest.value(QStringLiteral("action")).toString();
    ++requests[action];
    if (action == QStringLiteral("save_task")) ++saveEffects;
    if (mode == Mode::ReentrantShutdown) { BAR_PanelShutdown(); Pump(); return 0; }
    if (mode == Mode::TransportFail) return 0;
    if (mode == Mode::Unterminated) return 1; // untouched sentinel buffer has no NUL
    QJsonObject response = Base();
    if (mode == Mode::BackendError) {
        response.insert(QStringLiteral("ok"), false);
        response.insert(QStringLiteral("message"), QString::fromWCharArray(L"文件检查失败"));
    } else if (action == QStringLiteral("list_caches")) {
        response.insert(QStringLiteral("default_cache_root"), QStringLiteral("C:/cache"));
        response.insert(QStringLiteral("default_logs_directory"), QStringLiteral("C:/logs"));
        response.insert(QStringLiteral("default_output_directory"), QStringLiteral("C:/output"));
        response.insert(QStringLiteral("caches"), QJsonArray{QJsonObject{
            {QStringLiteral("path"), QStringLiteral("C:/cache/3")}, {QStringLiteral("name"), QStringLiteral("3")},
            {QStringLiteral("modified_utc"), QStringLiteral("2026-10-09T00:00:00Z")}}});
    } else if (action == QStringLiteral("inspect_cache")) {
        response.insert(QStringLiteral("cache"), QJsonObject{{QStringLiteral("path"), QStringLiteral("C:\\cache\\3")},
            {QStringLiteral("frame_count"), mode == Mode::FractionalFrames ? 1672.5 : 1672.0},
            {QStringLiteral("header_bytes"), 200000}, {QStringLiteral("ipo_bytes"), 500000},
            {QStringLiteral("first_scene_time"), 0.04}, {QStringLiteral("last_scene_time"), 69.4242},
            {QStringLiteral("repeated_time_count"), 1}, {QStringLiteral("backward_time_count"), 0},
            {QStringLiteral("non_uniform_scene_times"), true}, {QStringLiteral("validation_scope"), QStringLiteral("header_prefix_only")}});
        response.insert(QStringLiteral("session"), QJsonValue(QJsonValue::Null));
        response.insert(QStringLiteral("suggested_scene_path"), QStringLiteral("C:/scenes/temp/scene.xscene"));
    } else if (action == QStringLiteral("refresh_scene")) {
        auto camera = Camera(0, true);
        if (mode == Mode::InvalidCamera) camera.insert(QStringLiteral("position"), QJsonArray{1.0, 2.0});
        response.insert(QStringLiteral("scene"), QJsonObject{{QStringLiteral("path"), QStringLiteral("C:\\scenes\\temp\\scene.xscene")},
            {QStringLiteral("name"), QStringLiteral("temp")}, {QStringLiteral("sha256"), QString(64, QLatin1Char('a'))},
            {QStringLiteral("levels"), QJsonArray{QStringLiteral("base")}},
            {QStringLiteral("cameras"), QJsonArray{camera, Camera(1, false)}}});
    } else if (action == QStringLiteral("check_task")) {
        response.insert(QStringLiteral("valid"), true);
    } else if (action == QStringLiteral("save_task")) {
        response.insert(QStringLiteral("valid"), true);
        response.insert(QStringLiteral("plan_path"), QStringLiteral("C:\\output\\task.json"));
    } else Check(false, "known action");
    if (mode == Mode::UnsafeFlag) response.insert(QStringLiteral("native_loaded"), true);
    const QString result = mode == Mode::Malformed ? QStringLiteral("{") :
        QString::fromUtf8(QJsonDocument(response).toJson(QJsonDocument::Compact));
    const std::wstring wide = result.toStdWString();
    Check(wide.size() + 1 <= static_cast<std::size_t>(capacity), "mock response fits");
    std::copy(wide.begin(), wide.end(), output); output[wide.size()] = L'\0';
    return 1;
}
const wchar_t* __cdecl Picker(int kind) {
    if (shutdownInPicker) { BAR_PanelShutdown(); Pump(); }
    if (deleteOwnerInPicker && ownerToDelete) { delete ownerToDelete; ownerToDelete = nullptr; }
    switch (kind) {
    case 1: return L"C:/cache/3";
    case 2: return L"C:/scenes/temp/scene.xscene";
    case 3: return L"C:/new-output";
    default: return L"C:/output/task.json";
    }
}
QDialog* OpenPanel(QMainWindow& owner) {
    mode = Mode::Normal; shutdownInPicker = false;
    Check(BAR_PanelConfigure(Data) == 1, "configure after host accepted");
    Check(BAR_PanelShow() == 1, "show accepted"); Pump();
    QDialog* dialog = Dialog(); Check(dialog != nullptr, "dialog created");
    Check(dialog->parentWidget() == &owner, "verified editor owns dialog"); return dialog;
}
void Ready(QDialog* dialog) {
    auto* choices = Control<QComboBox>(dialog, "cacheChoices");
    choices->setCurrentIndex(1);
    Control<QPushButton>(dialog, "readScene")->click();
    Control<QComboBox>(dialog, "cameraChoices")->setCurrentIndex(1);
    Control<QPushButton>(dialog, "checkTask")->click();
    Check(Control<QPushButton>(dialog, "saveTask")->isEnabled(), "valid task enables save");
}
void Stop() { BAR_PanelShutdown(); Pump(); Check(!Dialog(), "panel destroyed on shutdown"); }
}

int main(int argc, char** argv) {
    QApplication app(argc, argv); mainThread = GetCurrentThreadId();
    const int fixtureFont = QFontDatabase::addApplicationFont(QStringLiteral("C:/Windows/Fonts/msyh.ttc"));
    std::printf("Offline font database: application_font_id=%d, families=%d\n", fixtureFont, QFontDatabase().families().size());
    Check(fixtureFont >= 0 && !QFontDatabase::applicationFontFamilies(fixtureFont).isEmpty(),
        "offline fixture font loaded (production inherits editor font)");
    if (fixtureFont >= 0 && !QFontDatabase::applicationFontFamilies(fixtureFont).isEmpty())
        app.setFont(QFont(QFontDatabase::applicationFontFamilies(fixtureFont).front(), 9));
    Check(GetModuleHandleW(L"TaleWorlds.Native.dll") == nullptr, "Native.dll absent");
    Check(BAR_PanelConfigure(Data) == 0, "configure before verified menu rejected");
    Check(BAR_PanelShow() == 0, "unconfigured show rejected");
    QMainWindow owner; Setup(owner);
    QPalette sentinel = owner.palette(); sentinel.setColor(QPalette::Window, QColor(30, 80, 110));
    owner.setPalette(sentinel); QFont font = owner.font(); font.setPointSize(13); owner.setFont(font);
    Check(bar_menu_testing::InitializeForWindow(&owner, Log, Open) == 1, "offline owner menu queued"); Pump();
    Check(BAR_MenuGetStatus() == 2, "owner menu installed");
    Check(BAR_PanelShow() == 0, "menu alone cannot show unconfigured panel");
    bar_panel_testing::SetPicker(Picker);
    QDialog* dialog = OpenPanel(owner);
    Check(!dialog->isModal() && dialog->isVisible(), "modeless dialog visible");
    Check(dialog->testAttribute(Qt::WA_WindowPropagation), "top-level palette/font propagation enabled");
    Check(dialog->palette().color(QPalette::Window) == owner.palette().color(QPalette::Window), "palette inherited from editor");
    Check(dialog->font().pointSize() == 13, "font inherited from editor");
    Check(dialog->style() == owner.style() && dialog->styleSheet().isEmpty(), "host style used without custom stylesheet");
    Check(!Control<QPushButton>(dialog, "startRender")->isEnabled(), "render always disabled");
    Check(requests[QStringLiteral("list_caches")] == 1 && requests[QStringLiteral("inspect_cache")] == 0,
        "opening lists metadata without auto-selecting cache");
    const int listBefore = requests[QStringLiteral("list_caches")];
    Check(BAR_PanelShow() == 1, "repeat show queued"); Pump();
    Check(Dialog() == dialog && requests[QStringLiteral("list_caches")] == listBefore, "single window repeated activation");
    dialog->close(); Check(!dialog->isVisible(), "close hides modeless dialog");
    Check(BAR_PanelShow() == 1, "reopen queued"); Pump(); Check(Dialog() == dialog && dialog->isVisible(), "close then reopen same dialog");
    Ready(dialog);
    Check(Control<QLineEdit>(dialog, "cachePath")->text() == QStringLiteral("C:\\cache\\3"), "forward-slash picker path accepts canonical response");
    const auto settings = lastRequest.value(QStringLiteral("settings")).toObject();
    Check(settings.value(QStringLiteral("start_frame")).toInt() == 1 && settings.value(QStringLiteral("end_frame")).toInt() == 120, "short range defaults");
    Check(settings.value(QStringLiteral("output_fps")).toDouble() == 60 && settings.value(QStringLiteral("width")).toInt() == 1920, "output settings encoded");
    Check(settings.value(QStringLiteral("scene_levels")).toArray().size() == 1, "scene levels encoded");
    Control<QComboBox>(dialog, "cameraChoices")->setCurrentIndex(2);
    const int checkBefore = requests[QStringLiteral("check_task")];
    Control<QPushButton>(dialog, "checkTask")->click();
    Check(requests[QStringLiteral("check_task")] == checkBefore, "nested camera rejected before callback");
    Control<QComboBox>(dialog, "cameraChoices")->setCurrentIndex(1);
    Control<QSpinBox>(dialog, "outputWidth")->setValue(1921);
    Control<QPushButton>(dialog, "checkTask")->click();
    Check(requests[QStringLiteral("check_task")] == checkBefore && !Control<QPushButton>(dialog, "saveTask")->isEnabled(), "odd width refuses task");
    Control<QSpinBox>(dialog, "outputWidth")->setValue(1920);
    Control<QSpinBox>(dialog, "startFrame")->setValue(150);
    Control<QPushButton>(dialog, "checkTask")->click();
    Check(requests[QStringLiteral("check_task")] == checkBefore, "reversed frame range refuses callback");
    Control<QSpinBox>(dialog, "startFrame")->setValue(1);
    Control<QPushButton>(dialog, "checkTask")->click();
    const int savesBefore = requests[QStringLiteral("save_task")];
    Control<QPushButton>(dialog, "saveTask")->click();
    Check(requests[QStringLiteral("save_task")] == savesBefore + 1 && saveEffects == 1, "save callback exactly once");
    Check(Control<QPlainTextEdit>(dialog, "taskReport")->toPlainText().contains(QString::fromWCharArray(L"尚未渲染")), "saved plan does not claim render");
    for (Mode invalid : {Mode::TransportFail, Mode::Malformed, Mode::Unterminated, Mode::UnsafeFlag, Mode::BackendError}) {
        mode = invalid; const int before = requests[QStringLiteral("check_task")];
        Control<QPushButton>(dialog, "checkTask")->click();
        Check(requests[QStringLiteral("check_task")] == before + 1, "failed transport/business action never retries");
        Check(!Control<QPushButton>(dialog, "saveTask")->isEnabled(), "bad response never enables save");
    }
    mode = Mode::Normal; Control<QPushButton>(dialog, "checkTask")->click();
    mode = Mode::TransportFail; const int effectsBefore = saveEffects;
    Control<QPushButton>(dialog, "saveTask")->click();
    Check(saveEffects == effectsBefore + 1, "ambiguous save transport failure never repeats write");
    mode = Mode::FractionalFrames;
    Control<QPushButton>(dialog, "browseCache")->click();
    Check(!Control<QPushButton>(dialog, "checkTask")->isEnabled(), "fractional frame count rejected and old metadata cleared");
    mode = Mode::Normal; Control<QPushButton>(dialog, "browseCache")->click();
    mode = Mode::InvalidCamera; Control<QPushButton>(dialog, "readScene")->click();
    Check(Control<QComboBox>(dialog, "cameraChoices")->count() == 0 && !Control<QPushButton>(dialog, "checkTask")->isEnabled(), "invalid camera array refuses scene");
    mode = Mode::Normal; Control<QPushButton>(dialog, "readScene")->click();
    Control<QComboBox>(dialog, "cameraChoices")->setCurrentIndex(1);
    Control<QPushButton>(dialog, "checkTask")->click();
    owner.setPalette(app.palette()); owner.setFont(app.font()); Pump();
    Check(dialog->palette().color(QPalette::Window) == owner.palette().color(QPalette::Window), "palette tracks parent updates");
    Check(dialog->font() == owner.font(), "font tracks parent updates");
    if (argc > 1) Check(dialog->grab().save(QString::fromLocal8Bit(argv[1]), "PNG"), "own offscreen panel snapshot written");
    Stop();
    Check(BAR_PanelConfigure(Data) == 1 && BAR_PanelShow() == 1, "pending show configured");
    BAR_PanelShutdown(); Pump(); Check(!Dialog() && BAR_PanelShow() == 0, "generation cancels pending show and callback");
    dialog = OpenPanel(owner);
    Check(BAR_PanelConfigure(Data) == 1, "reconfiguration accepted");
    Pump(); Check(!Dialog(), "reconfiguration destroys previous dialog");
    Check(BAR_PanelShow() == 1, "new configuration show accepted"); Pump();
    Check(Dialog() != nullptr, "new configuration gets valid dialog"); Stop();
    // Simulated nested picker loops: no OS dialog is opened by the harness.
    for (const char* picker : {"browseCache", "browseScene", "browseOutput", "saveTask"}) {
        dialog = OpenPanel(owner); Ready(dialog);
        const int before = requests[QStringLiteral("inspect_cache")] + requests[QStringLiteral("refresh_scene")] + requests[QStringLiteral("save_task")];
        shutdownInPicker = true; QPointer<QDialog> alive(dialog);
        Control<QPushButton>(dialog, picker)->click();
        Check(!alive && !Dialog(), "shutdown inside picker destroys dialog safely");
        const int after = requests[QStringLiteral("inspect_cache")] + requests[QStringLiteral("refresh_scene")] + requests[QStringLiteral("save_task")];
        Check(before == after, "picker response ignored after shutdown without data callback");
        shutdownInPicker = false;
    }
    dialog = OpenPanel(owner);
    mode = Mode::ReentrantShutdown;
    Control<QComboBox>(dialog, "cacheChoices")->setCurrentIndex(1);
    Check(!Dialog(), "shutdown inside metadata callback cannot access destroyed InspectCache label");
    mode = Mode::Normal;
    BAR_MenuShutdown(); Pump();
    auto* transient = new QMainWindow; Setup(*transient);
    Check(bar_menu_testing::InitializeForWindow(transient, Log, Open) == 1, "transient owner menu accepted"); Pump();
    dialog = OpenPanel(*transient);
    deleteOwnerInPicker = true; ownerToDelete = transient;
    QPointer<QDialog> alive(dialog); Control<QPushButton>(dialog, "browseCache")->click();
    Check(!alive && !Dialog(), "owner destroyed during picker safely closes panel");
    deleteOwnerInPicker = false; BAR_PanelShutdown(); BAR_MenuShutdown(); Pump();
    Check(GetModuleHandleW(L"TaleWorlds.Native.dll") == nullptr, "Native.dll never loaded");
    std::printf("PanelBridgeTests: %d checks passed (Qt %s, offscreen, mock file service).\n", checks, qVersion());
    return 0;
}
