// Own Qt5.11.2 offscreen fixture + managed-queue mock only. Never loads the game.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <QtCore/QCoreApplication>
#include <QtCore/QEvent>
#include <QtCore/QJsonArray>
#include <QtCore/QJsonDocument>
#include <QtCore/QJsonObject>
#include <QtCore/QPointer>
#include <QtCore/QTimer>
#include <QtGui/QFontDatabase>
#include <QtGui/QFont>
#include <QtGui/QPalette>
#include <QtWidgets/QApplication>
#include <QtWidgets/QCheckBox>
#include <QtWidgets/QComboBox>
#include <QtWidgets/QDialog>
#include <QtWidgets/QDoubleSpinBox>
#include <QtWidgets/QLabel>
#include <QtWidgets/QLineEdit>
#include <QtWidgets/QMainWindow>
#include <QtWidgets/QMenu>
#include <QtWidgets/QMenuBar>
#include <QtWidgets/QPlainTextEdit>
#include <QtWidgets/QPushButton>
#include <cstdio>
#include <algorithm>
#include <cstdlib>
#include <map>
#include <string>
#include "../../Source/Native/RenderMenuBridge.h"
#include "../../Source/Native/RenderPanelBridge.h"
#include "../../Source/Native/ResourcePicker.h"
#include "../../Source/Native/CharacterComposerWidget.h"
#include "../../Source/Native/RoutePlannerWidget.h"

namespace {
int checks = 0;
enum class Mode { Normal, Disconnected, TransportFail, BadJson, NoNul, OldSchema,
    WrongAction, InvalidId, InvalidKind, InvalidOwned, InvalidState, TooManyCommands, BackendError,
    BadAck, ReentrantShutdown, DeleteOwner, ResourceMalformed, ResourceOffsetMismatch, ResourceRevisionChange, ResourceOldScene, RemovedCharacter,
    InvalidSelectedId, InvalidSelectedType };
Mode mode = Mode::Normal;
std::map<QString, int> requests;
QJsonObject lastRequest;
QJsonArray history;
DWORD guiThread = 0;
QMainWindow* ownerToDelete = nullptr;
QString fixtureName = QStringLiteral("preview_resource");
const QString object1 = QStringLiteral("11111111111111111111111111111111");
const QString object2 = QStringLiteral("22222222222222222222222222222222");
const QString object3 = QStringLiteral("33333333333333333333333333333333");
const QString object4 = QStringLiteral("44444444444444444444444444444444");
const QString object5 = QStringLiteral("55555555555555555555555555555555");
const QString object6 = QStringLiteral("66666666666666666666666666666666");
const QString commandId = QStringLiteral("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
const QString catalogRevision = QStringLiteral("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
const QString changedRevision = QStringLiteral("cccccccccccccccccccccccccccccccc");
std::map<QString, QVector<int>> resourceOffsets;
std::map<QString, QVector<QString>> resourceTargets;
bool revisionSwitched = false;
QString sceneRevision = QStringLiteral("1");
bool includeSceneSelection = false;
QString nativeSceneSelection;

void Check(bool condition, const char* message) {
    ++checks;
    if (!condition) { std::fprintf(stderr, "FAILED: %s\n", message); std::exit(1); }
}
void __cdecl Log(const wchar_t*) {}
void __cdecl Open() { BAR_PanelShow(); }
void Pump() {
    QCoreApplication::sendPostedEvents(nullptr, QEvent::MetaCall);
    QCoreApplication::processEvents();
    QCoreApplication::sendPostedEvents(nullptr, QEvent::MetaCall);
    QCoreApplication::processEvents();
}
void Setup(QMainWindow& window) {
    window.menuBar()->setObjectName(QStringLiteral("menuBar"));
    window.menuBar()->addMenu(QStringLiteral("Help"))->setObjectName(QStringLiteral("menuHelp"));
}
QDialog* Dialog() {
    for (QWidget* widget : QApplication::topLevelWidgets())
        if (widget->objectName() == QStringLiteral("BannerlordAnimationRender.Panel"))
            return static_cast<QDialog*>(widget);
    return nullptr;
}
template<typename T> T* Item(QDialog* dialog, const char* name) {
    T* item = dialog->findChild<T*>(QLatin1String(name)); Check(item != nullptr, name); return item;
}
bar_resources::ResourcePicker* Picker(QDialog* dialog, const char* name) {
    return static_cast<bar_resources::ResourcePicker*>(Item<QComboBox>(dialog, name));
}
bar_resources::CharacterComposerWidget* Composer(QDialog* dialog) {
    return static_cast<bar_resources::CharacterComposerWidget*>(Item<QWidget>(dialog, "directorCharacterComposer"));
}
bar_resources::RoutePlannerWidget* Route(QDialog* dialog) {
    return static_cast<bar_resources::RoutePlannerWidget*>(Item<QGroupBox>(dialog, "directorRoutePlanner"));
}
QJsonObject Resource(const QString& kind, const QString& id, const QString& name, const QString& skeleton = QString()) {
    return {{QStringLiteral("kind"), kind}, {QStringLiteral("id"), id}, {QStringLiteral("name"), name},
        {QStringLiteral("category"), kind}, {QStringLiteral("skeleton"), skeleton}};
}
QJsonArray Catalog(const QString& kind, const QString& target = QString()) {
    if (kind == QStringLiteral("animation")) {
        QJsonArray entries{Resource(kind, QStringLiteral("act_idle"), QString::fromWCharArray(L"待机"), QStringLiteral("human_skeleton")),
            Resource(kind, QStringLiteral("anim_bird_idle"), QString::fromWCharArray(L"鸟待机"), QStringLiteral("bird_skeleton"))};
        if (target == object4 || target == object5 || target == object6)
            entries[1] = Resource(kind, QStringLiteral("anim_character_idle"), QString::fromWCharArray(L"人物待机"), QStringLiteral("human_skeleton"));
        for (int row = 2; row < 130; ++row) entries.append(Resource(kind,
            QStringLiteral("anim_catalog_%1").arg(row), QStringLiteral("Catalog animation %1").arg(row), QStringLiteral("human_skeleton")));
        return entries;
    }
    if (kind == QStringLiteral("character")) return QJsonArray{
        Resource(kind, QStringLiteral("character_captain"), QString::fromWCharArray(L"骑士"), QStringLiteral("human_skeleton")),
        Resource(kind, QStringLiteral("character_archer"), QString::fromWCharArray(L"弓箭手"), QStringLiteral("human_skeleton"))};
    if (kind == QStringLiteral("path")) return QJsonArray{
        Resource(kind, QStringLiteral("scene_path_garden"), QString::fromWCharArray(L"花园路线")),
        Resource(kind, QStringLiteral("scene_path_bridge"), QString::fromWCharArray(L"桥梁路线"))};
    return QJsonArray{Resource(kind, kind + QStringLiteral("_iron"), kind + QStringLiteral(" iron")),
        Resource(kind, kind + QStringLiteral("_cloth"), kind + QStringLiteral(" cloth"))};
}
QJsonObject Object(const QString& id, const char* kind, bool skeleton, bool owned = true) {
    return {{QStringLiteral("id"), id}, {QStringLiteral("name"), fixtureName},
        {QStringLiteral("kind"), QLatin1String(kind)}, {QStringLiteral("has_skeleton"), skeleton},
        {QStringLiteral("owned"), owned}, {QStringLiteral("route_playing"), false}, {QStringLiteral("route_message"), QString()}};
}
QJsonObject Command(const char* state, const char* message) {
    return {{QStringLiteral("id"), commandId}, {QStringLiteral("action"), QStringLiteral("director_add_prefab")},
        {QStringLiteral("state"), QLatin1String(state)}, {QStringLiteral("message"), QLatin1String(message)}};
}
int __cdecl Data(const wchar_t* input, wchar_t* output, int capacity) {
    Check(output && capacity == 262144, "fixed capacity before queue operation");
    Check(GetCurrentThreadId() == guiThread, "callback on owning Qt GUI thread");
    const QString text = QString::fromWCharArray(input);
    Check(text.size() + 1 <= 65536, "bounded request including terminator");
    const auto document = QJsonDocument::fromJson(text.toUtf8());
    Check(document.isObject(), "request JSON object"); lastRequest = document.object();
    Check(lastRequest.value(QStringLiteral("schema_version")).toInt() == 2, "schema2 request");
    const QString action = lastRequest.value(QStringLiteral("action")).toString(); ++requests[action];
    if (mode == Mode::ReentrantShutdown) { BAR_PanelShutdown(); Pump(); return 0; }
    if (mode == Mode::DeleteOwner) { delete ownerToDelete; ownerToDelete = nullptr; Pump(); return 0; }
    if (mode == Mode::TransportFail) return 0;
    if (mode == Mode::NoNul) return 1;
    QJsonObject response{{QStringLiteral("ok"), mode != Mode::BackendError},
        {QStringLiteral("action"), action}, {QStringLiteral("schema_version"), 2},
        {QStringLiteral("scene_revision"), sceneRevision},
        {QStringLiteral("message"), QStringLiteral("queued or snapshot")},
        {QStringLiteral("errors"), QJsonArray()}};
    if (mode == Mode::OldSchema) response.insert(QStringLiteral("schema_version"), 1);
    if (mode == Mode::WrongAction) response.insert(QStringLiteral("action"), QStringLiteral("save_task"));
    if (mode == Mode::BackendError) response.insert(QStringLiteral("message"), QStringLiteral("backend rejected"));
    if (action == QStringLiteral("director_status")) {
        if (includeSceneSelection) response.insert(QStringLiteral("selected_object_id"), nativeSceneSelection);
        if (mode == Mode::InvalidSelectedId) response.insert(QStringLiteral("selected_object_id"), QStringLiteral("not_an_object_id"));
        if (mode == Mode::InvalidSelectedType) response.insert(QStringLiteral("selected_object_id"), 17);
        response.insert(QStringLiteral("connected"), mode != Mode::Disconnected);
        response.insert(QStringLiteral("connection_message"), QString::fromWCharArray(
            mode == Mode::Disconnected ? L"打开关卡后自动连接；选择人物与装备即可创建。" : L"场景已自动连接。"));
        response.insert(QStringLiteral("scene_name"), QStringLiteral("fixture_scene"));
        QJsonObject first = Object(object1, "prefab", true);
        if (mode == Mode::InvalidId) first.insert(QStringLiteral("id"), QStringLiteral("untrusted"));
        if (mode == Mode::InvalidKind) first.insert(QStringLiteral("kind"), QStringLiteral("arbitrary"));
        if (mode == Mode::InvalidOwned) first.remove(QStringLiteral("owned"));
        QJsonArray objects{first, Object(object2, "mesh", false), Object(object3, "scene_entity", true, false)};
        if (mode != Mode::RemovedCharacter) objects.append(Object(object4, "character", true));
        objects.append(Object(object5, "character", true)); objects.append(Object(object6, "character", true));
        response.insert(QStringLiteral("objects"), objects);
        QJsonArray commands = history;
        if (mode == Mode::InvalidState) commands = QJsonArray{Command("unexpected", "invalid")};
        if (mode == Mode::TooManyCommands)
            for (int i = 0; i < 17; ++i) commands.append(Command("queued", "too many"));
        response.insert(QStringLiteral("commands"), commands);
        response.insert(QStringLiteral("camera_playing"), false);
        response.insert(QStringLiteral("sound_playing"), true);
        response.insert(QStringLiteral("route_playing"), false);
        response.insert(QStringLiteral("resource_revision"), catalogRevision);
        response.insert(QStringLiteral("resource_state"), QStringLiteral("ready"));
    } else if (action == QStringLiteral("director_resources")) {
        const QString kind = lastRequest.value(QStringLiteral("resource_kind")).toString();
        Check(kind == QStringLiteral("animation") || kind == QStringLiteral("character") || kind == QStringLiteral("head") ||
            kind == QStringLiteral("body") || kind == QStringLiteral("leg") || kind == QStringLiteral("gloves") ||
            kind == QStringLiteral("cape") || kind == QStringLiteral("weapon") || kind == QStringLiteral("path"), "directory kind is explicit supported resource class");
        const int offset = lastRequest.value(QStringLiteral("offset")).toInt(-1);
        const int limit = lastRequest.value(QStringLiteral("limit")).toInt(-1);
        Check(offset >= 0 && limit == 128, "resource directory uses bounded pages of 128");
        const QString target = lastRequest.value(QStringLiteral("target_id")).toString();
        Check(lastRequest.value(QStringLiteral("target_id")).isString() && (kind == QStringLiteral("animation") || target.isEmpty()),
            "only animation directory receives selected skeletal target id");
        resourceOffsets[kind].append(offset);
        resourceTargets[kind].append(target);
        const QJsonArray full = Catalog(kind, target);
        QJsonArray page;
        for (int row = offset; row < full.size() && row < offset + limit; ++row) page.append(full.at(row));
        if (mode == Mode::ResourceMalformed && !page.isEmpty()) {
            QJsonObject broken = page.at(0).toObject(); broken.remove(QStringLiteral("skeleton")); page[0] = broken;
        }
        response.insert(QStringLiteral("state"), QStringLiteral("catalog"));
        if (mode == Mode::ResourceOldScene) response.insert(QStringLiteral("scene_revision"), QStringLiteral("0"));
        if (mode == Mode::ResourceRevisionChange && kind == QStringLiteral("animation") && offset >= 128) revisionSwitched = true;
        response.insert(QStringLiteral("resource_revision"), mode == Mode::ResourceRevisionChange && kind == QStringLiteral("animation") && revisionSwitched ? changedRevision : catalogRevision);
        response.insert(QStringLiteral("resource_state"), QStringLiteral("ready"));
        response.insert(QStringLiteral("resource_message"), QStringLiteral("mock directory ready"));
        response.insert(QStringLiteral("resource_total"), full.size());
        response.insert(QStringLiteral("resource_count"), page.size());
        response.insert(QStringLiteral("resource_scanned"), 1000);
        response.insert(QStringLiteral("resource_offset"), mode == Mode::ResourceOffsetMismatch ? offset + 1 : offset);
        response.insert(QStringLiteral("resources"), page);
    } else {
        response.insert(QStringLiteral("state"), mode == Mode::BadAck ? QStringLiteral("applied") : QStringLiteral("queued"));
        response.insert(QStringLiteral("command_id"), commandId);
    }
    const std::wstring json = mode == Mode::BadJson ? L"{broken" :
        QString::fromUtf8(QJsonDocument(response).toJson(QJsonDocument::Compact)).toStdWString();
    Check(json.size() + 1 <= static_cast<std::size_t>(capacity), "mock response bounded");
    std::copy(json.begin(), json.end(), output); output[json.size()] = 0; return 1;
}
void Refresh(QDialog* dialog) { Item<QPushButton>(dialog, "directorRefresh")->click(); Pump(); }
void FinishResources(QDialog* dialog, int rounds = 8) {
    for (int round = 0; round < rounds; ++round) {
        const int before = requests[QStringLiteral("director_resources")];
        Refresh(dialog);
        Check(requests[QStringLiteral("director_resources")] <= before + 3, "status poll performs at most three bounded directory pages");
    }
}
void LoadResources(QDialog* dialog, int rounds = 8) {
    Item<QPushButton>(dialog, "directorRefreshResources")->click(); Pump();
    FinishResources(dialog, rounds);
}
void Stop() { BAR_PanelShutdown(); BAR_MenuShutdown(); Pump(); }
}

int main(int argc, char** argv) {
    QApplication app(argc, argv); guiThread = GetCurrentThreadId();
    QFontDatabase::addApplicationFont(QStringLiteral("C:/Windows/Fonts/msyh.ttc"));
    app.setFont(QFont(QStringLiteral("Microsoft YaHei"), 9)); // fixture only
    Check(!GetModuleHandleW(L"TaleWorlds.Native.dll"), "no Native host loaded");
    Check(BAR_PanelConfigure(Data) == 0 && BAR_PanelShow() == 0, "panel rejects unaccepted host");
    QMainWindow window; Setup(window);
    QPalette palette = window.palette(); palette.setColor(QPalette::Window, QColor(211, 223, 227));
    window.setPalette(palette); window.setFont(QFont(QStringLiteral("Microsoft YaHei"), 10));
    Check(bar_menu_testing::InitializeForWindow(&window, Log, Open) == 1, "own menu fixture queued");
    Pump(); Check(BAR_MenuGetStatus() == 2, "own fixture installed");
    Check(BAR_PanelConfigure(nullptr) == 0, "null callback rejected");
    Check(BAR_PanelConfigure(Data) == 1 && BAR_PanelShow() == 1, "director panel queued");
    Pump(); QDialog* dialog = Dialog(); Check(dialog && dialog->isVisible() && !dialog->isModal(), "visible modeless panel");
    Check(dialog->windowTitle() == QString::fromWCharArray(L"动画编排"), "resource panel title");
    Check(dialog->parentWidget() == &window, "verified owner parent");
    Check(dialog->testAttribute(Qt::WA_WindowPropagation), "palette/font propagation enabled");
    Check(dialog->palette().color(QPalette::Window) == palette.color(QPalette::Window), "palette inherits fixture owner");
    Check(dialog->font() == window.font() && dialog->style() == window.style(), "font/style inherit fixture owner");
    Check(dialog->styleSheet().isEmpty(), "no custom stylesheet");
    Check(!dialog->findChild<QPushButton*>(QStringLiteral("startRender")) &&
        !dialog->findChild<QComboBox*>(QStringLiteral("cacheChoices")), "legacy render/cache controls absent");
    Check(requests[QStringLiteral("director_status")] == 1, "initial snapshot exactly once");
    auto* timer = Item<QTimer>(dialog, "directorStatusTimer");
    Check(timer->interval() == 400 && timer->isActive(), "visible panel starts 400ms status polling");
    // Explicit-click assertions must not race a real 400ms wall-clock timeout.
    // The timer itself is exercised by direct signal below and on hide/reopen.
    timer->stop();
    Check(BAR_PanelShow() == 1, "repeat show accepted"); Pump(); Check(Dialog() == dialog, "single dialog reused");
    auto* add = Item<QPushButton>(dialog, "directorAddPrefab");
    auto* model = Item<QLineEdit>(dialog, "directorModelAsset");
    auto* objects = Item<QComboBox>(dialog, "directorObjects");
    auto* playAnimation = Item<QPushButton>(dialog, "directorPlayAnimation");
    auto* animation = Picker(dialog, "directorAnimationAsset");
    auto* report = Item<QPlainTextEdit>(dialog, "directorReport");
    Check(objects->count() == 7 && !playAnimation->isEnabled(), "snapshot objects including characters require selection");
    LoadResources(dialog);
    Check(animation->ResourceCount() == 130 && !animation->SelectedId().size(), "full paged animation directory available without manual ids");
    Check(resourceOffsets[QStringLiteral("animation")].contains(0) && resourceOffsets[QStringLiteral("animation")].contains(128), "animation directory continues into second page");
    for (const QString& kind : {QStringLiteral("animation"), QStringLiteral("character"), QStringLiteral("head"), QStringLiteral("body"),
        QStringLiteral("leg"), QStringLiteral("gloves"), QStringLiteral("cape"), QStringLiteral("weapon"), QStringLiteral("path")})
        Check(!resourceOffsets[kind].isEmpty(), "every resource kind loaded through bounded readonly directory");
    add->click(); Check(requests[QStringLiteral("director_add_prefab")] == 0, "empty resource rejected locally");
    model->setText(QStringLiteral("  preview_prefab  ")); add->click();
    Check(requests[QStringLiteral("director_add_prefab")] == 1 &&
        lastRequest.value(QStringLiteral("asset")).toString() == QStringLiteral("preview_prefab"), "trimmed prefab queued exactly once");
    Check(report->toPlainText().contains(QString::fromWCharArray(L"等待编辑器执行")), "queue acknowledgement is not execution claim");
    Item<QPushButton>(dialog, "directorAddMesh")->click();
    Check(lastRequest.value(QStringLiteral("action")).toString() == QStringLiteral("director_add_mesh"), "mesh action distinct");
    model->setText(QStringLiteral("existing_actor"));
    Item<QPushButton>(dialog, "directorBindEntity")->click();
    Check(lastRequest.value(QStringLiteral("action")).toString() == QStringLiteral("director_bind_entity") &&
        lastRequest.value(QStringLiteral("asset")).toString() == QStringLiteral("existing_actor"), "existing entity binding queued by name");
    Check(Item<QPushButton>(dialog, "directorBindEntity")->toolTip().contains(QString::fromWCharArray(L"不会被删除")),
        "bind tooltip distinguishes referenced entity lifetime");
    Check(objects->itemText(3).contains(QString::fromWCharArray(L"已绑定")), "snapshot ownership visible");
    model->setText(QString(QChar(0)) + QStringLiteral("asset")); const int beforeInvalid = requests[QStringLiteral("director_add_prefab")];
    add->click(); Check(requests[QStringLiteral("director_add_prefab")] == beforeInvalid, "control character asset rejected");
    Check(model->maxLength() == 256, "asset length bounded");
    objects->setCurrentIndex(2); Check(!playAnimation->isEnabled(), "mesh without skeleton cannot play animation");
    objects->setCurrentIndex(3); Check(!playAnimation->isEnabled(), "bound skeleton target still requires catalog animation selection");
    objects->setCurrentIndex(1); Check(!playAnimation->isEnabled(), "skeleton target does not implicitly choose animation");
    FinishResources(dialog);
    animation->SelectId(QStringLiteral("act_idle")); Check(playAnimation->isEnabled(), "catalog animation plus skeleton target enables playback");
    Item<QDoubleSpinBox>(dialog, "directorAnimationSpeed")->setValue(2);
    Item<QCheckBox>(dialog, "directorAnimationLoop")->setChecked(false); playAnimation->click();
    Check(lastRequest.value(QStringLiteral("target_id")).toString() == object1 &&
        lastRequest.value(QStringLiteral("asset")).toString() == QStringLiteral("act_idle") &&
        lastRequest.value(QStringLiteral("speed")).toDouble() == 2 && !lastRequest.value(QStringLiteral("loop")).toBool(),
        "animation carries hidden resource id and selected target speed loop");
    const int beforeUnknownAnimation = requests[QStringLiteral("director_play_animation")];
    animation->lineEdit()->setText(QStringLiteral("unknown animation")); playAnimation->click();
    Check(requests[QStringLiteral("director_play_animation")] == beforeUnknownAnimation, "unknown animation text does not replay stale selected id");
    animation->SelectId(QStringLiteral("act_idle"));
    objects->setCurrentIndex(3); FinishResources(dialog); animation->SelectId(QStringLiteral("act_idle")); playAnimation->click();
    Check(lastRequest.value(QStringLiteral("target_id")).toString() == object3, "bound entity uses its managed id");
    objects->setCurrentIndex(1);
    Item<QPushButton>(dialog, "directorStopAnimation")->click();
    Check(lastRequest.value(QStringLiteral("action")).toString() == QStringLiteral("director_stop_animation") &&
        lastRequest.value(QStringLiteral("target_id")).toString() == object1, "animation stop uses same target");
    Refresh(dialog); Check(objects->currentData().toString() == object1, "snapshot refresh preserves selection by id");
    auto* composer = Composer(dialog);
    Check(composer->Character()->ResourceCount() == 2 && composer->Character()->SelectedId().isEmpty(), "character templates listed without automatic choice");
    const char* equipmentSlots[] = {"head", "body", "leg", "gloves", "cape", "weapon0", "weapon1", "weapon2", "weapon3"};
    for (const char* slot : equipmentSlots)
        Check(composer->Equipment(slot)->ResourceCount() == 4 && composer->Equipment(slot)->SelectedId() == QStringLiteral("__keep__"),
            "equipment dropdown contains matching catalog plus keep and empty choices");
    composer->Character()->SelectId(QStringLiteral("character_captain"));
    Check(composer->SkeletonLabel()->text().contains(QStringLiteral("human_skeleton")), "template selection displays automatically matched skeleton");
    composer->Equipment("body")->SelectId(QStringLiteral("body_iron"));
    composer->Equipment("leg")->SelectId(QStringLiteral("__none__"));
    composer->Equipment("weapon0")->SelectId(QStringLiteral("weapon_iron"));
    const int beforeCharacter = requests[QStringLiteral("director_create_character")];
    composer->CreateButton()->click();
    const QJsonArray equipment = lastRequest.value(QStringLiteral("equipment")).toArray();
    Check(requests[QStringLiteral("director_create_character")] == beforeCharacter + 1 &&
        lastRequest.value(QStringLiteral("asset")).toString() == QStringLiteral("character_captain") && equipment.size() == 9 &&
        lastRequest.value(QStringLiteral("placement")).toString() == QStringLiteral("camera_ground"),
        "character composition queues selected hidden template nine equipment slots and default camera ground placement once");
    Check(equipment.at(0).toString().isEmpty() && equipment.at(1).toString() == QStringLiteral("body_iron") &&
        equipment.at(2).toString() == QStringLiteral("__none__") && equipment.at(5).toString() == QStringLiteral("weapon_iron"),
        "character composition maps original empty and selected equipment by exact slot order");
    Check(composer->PlacementPicker()->count() == 3 && composer->PlacementPicker()->currentData().toString() == QStringLiteral("camera_ground"),
        "placement UI lists three supported spawn positions with camera ground default");
    for (int position : {1, 2}) {
        composer->PlacementPicker()->setCurrentIndex(position);
        const int beforePosition = requests[QStringLiteral("director_create_character")];
        composer->CreateButton()->click();
        Check(requests[QStringLiteral("director_create_character")] == beforePosition + 1 &&
            lastRequest.value(QStringLiteral("placement")).toString() == (position == 1 ? QStringLiteral("camera_center") : QStringLiteral("selected_anchor")),
            "character position choice queues exact hidden placement value once");
    }
    const int afterPlacementCreates = requests[QStringLiteral("director_create_character")];
    composer->PlacementPicker()->setCurrentIndex(-1); composer->CreateButton()->click();
    Check(requests[QStringLiteral("director_create_character")] == afterPlacementCreates && add->isEnabled(),
        "invalid local position choice rejects without queueing or disconnecting current scene");
    composer->PlacementPicker()->setCurrentIndex(0);
    composer->Character()->lineEdit()->setText(QStringLiteral("unknown person")); composer->CreateButton()->click();
    Check(requests[QStringLiteral("director_create_character")] == afterPlacementCreates, "unknown character search cannot replay stale template");
    composer->Character()->SelectId(QStringLiteral("character_captain"));
    composer->Equipment("body")->lineEdit()->setText(QStringLiteral("unknown armor")); composer->CreateButton()->click();
    Check(requests[QStringLiteral("director_create_character")] == afterPlacementCreates, "unknown equipment search cannot replay stale armor");
    composer->Equipment("body")->SelectId(QStringLiteral("body_iron"));
    auto* route = Route(dialog);
    Check(route->PathPicker()->ResourceCount() == 2, "original scene paths listed for route selection");
    animation->SelectId(QStringLiteral("anim_bird_idle"));
    Check(animation->SelectedId() == QStringLiteral("anim_bird_idle"), "fixture selects earlier target bird animation before character switch");
    const int characterTargetPageStart = resourceTargets[QStringLiteral("animation")].size();
    const int beforeStaleTargetAnimation = requests[QStringLiteral("director_play_animation")];
    objects->setCurrentIndex(4);
    Check(animation->SelectedId().isEmpty() && !playAnimation->isEnabled(), "target change immediately clears unconfirmed old animation and disables playback");
    playAnimation->click();
    Check(requests[QStringLiteral("director_play_animation")] == beforeStaleTargetAnimation, "target change cannot queue previous skeleton animation before directory reload");
    FinishResources(dialog);
    Check(resourceTargets[QStringLiteral("animation")].mid(characterTargetPageStart).contains(object4) &&
        !animation->SelectId(QStringLiteral("anim_bird_idle")) && animation->SelectId(QStringLiteral("anim_character_idle")),
        "character target reload forwards exact managed target id and excludes earlier target only animation");
    route->PathPicker()->SelectId(QStringLiteral("scene_path_garden"));
    Check(route->PlayButton()->isEnabled(), "choosing original path immediately enables selected character route playback");
    route->PathPicker()->lineEdit()->setText(QStringLiteral("unknown path"));
    Check(!route->PlayButton()->isEnabled(), "unknown path search immediately disables route playback");
    route->PathPicker()->SelectId(QStringLiteral("scene_path_garden"));
    Check(route->PlayButton()->isEnabled(), "reselecting known path immediately restores route playback");
    route->AddWalkingStep(); route->AddStationaryStep();
    route->AnimationPickers().at(0)->SelectId(QStringLiteral("act_idle"));
    route->AnimationPickers().at(1)->SelectId(QStringLiteral("anim_catalog_129"));
    qobject_cast<QDoubleSpinBox*>(route->Table()->cellWidget(0, 1))->setValue(60.0);
    qobject_cast<QDoubleSpinBox*>(route->Table()->cellWidget(0, 2))->setValue(5.0);
    qobject_cast<QDoubleSpinBox*>(route->Table()->cellWidget(1, 2))->setValue(2.5);
    const int beforeRoute = requests[QStringLiteral("director_play_route")];
    route->PlayButton()->click();
    const QJsonArray steps = lastRequest.value(QStringLiteral("steps")).toArray();
    Check(requests[QStringLiteral("director_play_route")] == beforeRoute + 1 &&
        lastRequest.value(QStringLiteral("target_id")).toString() == object4 &&
        lastRequest.value(QStringLiteral("path")).toString() == QStringLiteral("scene_path_garden") && steps.size() == 2,
        "route queues selected character and hidden original path id exactly once");
    Check(steps.at(0).toObject().value(QStringLiteral("end_percent")).toDouble() == 60.0 &&
        steps.at(0).toObject().value(QStringLiteral("duration")).toDouble() == 5.0 &&
        steps.at(0).toObject().value(QStringLiteral("animation")).toString() == QStringLiteral("act_idle") &&
        steps.at(1).toObject().value(QStringLiteral("end_percent")).toDouble() == -1.0 &&
        steps.at(1).toObject().value(QStringLiteral("duration")).toDouble() == 2.5 &&
        steps.at(1).toObject().value(QStringLiteral("animation")).toString() == QStringLiteral("anim_catalog_129"),
        "route steps preserve serialized arc percent stationary sentinel exact animation ids and timing order");
    route->AnimationPickers().at(1)->lineEdit()->setText(QStringLiteral("unknown motion")); route->PlayButton()->click();
    Check(requests[QStringLiteral("director_play_route")] == beforeRoute + 1, "unknown route animation rejected before queueing");
    Refresh(dialog);
    route->AnimationPickers().at(1)->SelectId(QStringLiteral("__pose__")); route->PlayButton()->click();
    Check(lastRequest.value(QStringLiteral("steps")).toArray().at(1).toObject().value(QStringLiteral("animation")).toString().isEmpty(),
        "route keep pose sentinel becomes empty engine animation");
    route->StopButton()->click();
    Check(lastRequest.value(QStringLiteral("action")).toString() == QStringLiteral("director_stop_route") &&
        lastRequest.value(QStringLiteral("target_id")).toString() == object4, "route stop targets same selected character");
    objects->setCurrentIndex(1);
    Item<QLineEdit>(dialog, "directorSoundAsset")->setText(QStringLiteral("event:/preview"));
    Item<QPushButton>(dialog, "directorPlaySound")->click();
    Check(lastRequest.value(QStringLiteral("asset")).toString() == QStringLiteral("event:/preview"), "sound event queued");
    Item<QPushButton>(dialog, "directorStopSound")->click();
    Check(lastRequest.value(QStringLiteral("action")).toString() == QStringLiteral("director_stop_sound"), "sound stop queued");
    Item<QDoubleSpinBox>(dialog, "directorCameraDx")->setValue(1.25);
    Item<QDoubleSpinBox>(dialog, "directorCameraDy")->setValue(-2);
    Item<QDoubleSpinBox>(dialog, "directorCameraDz")->setValue(0.5);
    Item<QDoubleSpinBox>(dialog, "directorCameraDuration")->setValue(4);
    Item<QPushButton>(dialog, "directorCameraPlay")->click();
    Check(lastRequest.value(QStringLiteral("dx")).toDouble() == 1.25 &&
        lastRequest.value(QStringLiteral("dy")).toDouble() == -2 && lastRequest.value(QStringLiteral("dz")).toDouble() == 0.5 &&
        lastRequest.value(QStringLiteral("duration")).toDouble() == 4, "world-axis total displacement and seconds queued");
    Check(Item<QDoubleSpinBox>(dialog, "directorCameraDx")->minimum() == -1000 &&
        Item<QDoubleSpinBox>(dialog, "directorCameraDx")->maximum() == 1000, "camera displacement bounds");
    Check(Item<QDoubleSpinBox>(dialog, "directorCameraDuration")->minimum() == 0.1 &&
        Item<QDoubleSpinBox>(dialog, "directorAnimationSpeed")->maximum() == 10, "duration/speed bounds match service");
    Item<QPushButton>(dialog, "directorCameraStop")->click();
    Check(lastRequest.value(QStringLiteral("action")).toString() == QStringLiteral("director_camera_stop"), "camera stop queued");
    Item<QPushButton>(dialog, "directorClear")->click();
    Check(lastRequest.value(QStringLiteral("action")).toString() == QStringLiteral("director_clear") &&
        !lastRequest.contains(QStringLiteral("target_id")), "clear targets service-owned resources only");
    history = QJsonArray{Command("applied", "resource applied")}; Refresh(dialog);
    Check(report->toPlainText().contains(QString::fromWCharArray(L"已执行")), "execution acknowledgement only from snapshot");
    history = QJsonArray{Command("failed", "missing asset")}; Refresh(dialog);
    Check(report->toPlainText().contains(QStringLiteral("missing asset")), "script failure visible");
    history = {};
    objects->setCurrentIndex(4); FinishResources(dialog); animation->SelectId(QStringLiteral("anim_character_idle"));
    Check(animation->SelectedId() == QStringLiteral("anim_character_idle"), "selected character scoped animation valid before object removal");
    const int removalPageStart = resourceTargets[QStringLiteral("animation")].size();
    mode = Mode::RemovedCharacter; Refresh(dialog);
    Check(objects->currentIndex() == 0 && animation->SelectedId().isEmpty() && !playAnimation->isEnabled(),
        "snapshot removal of selected object immediately clears stale animation and selected target");
    FinishResources(dialog);
    Check(resourceTargets[QStringLiteral("animation")].mid(removalPageStart).contains(QString()) &&
        !animation->SelectId(QStringLiteral("anim_character_idle")), "removed target reload returns global animation directory with empty target and cannot resurrect removed target only resource");
    mode = Mode::Normal; Refresh(dialog); objects->setCurrentIndex(1); FinishResources(dialog);
    mode = Mode::Disconnected; Refresh(dialog);
    Check(!add->isEnabled() && !playAnimation->isEnabled() && !composer->CreateButton()->isEnabled(), "disconnected create and preview commands disabled");
    const int disconnectedCharacterCount = requests[QStringLiteral("director_create_character")]; composer->CreateButton()->click();
    Check(requests[QStringLiteral("director_create_character")] == disconnectedCharacterCount, "unconnected character creation issues no command");
    Check(Item<QLabel>(dialog, "directorConnection")->text().contains(QString::fromWCharArray(L"自动连接")) &&
        !Item<QLabel>(dialog, "directorConnection")->text().contains(QStringLiteral("EditorDirectorScript")), "automatic scene connection instruction replaces manual script setup");
    Check(animation->ResourceCount() == 0 && Composer(dialog)->Character()->ResourceCount() == 0 && Route(dialog)->Table()->rowCount() == 0,
        "scene disconnect clears all resource catalogs and route rows");
    mode = Mode::Normal; Refresh(dialog); LoadResources(dialog); objects->setCurrentIndex(1); animation->SelectId(QStringLiteral("act_idle"));
    Check(add->isEnabled() && playAnimation->isEnabled(), "reconnect plus catalog selection enables valid actions");
    route->PathPicker()->SelectId(QStringLiteral("scene_path_garden")); route->AddWalkingStep();
    composer->Character()->SelectId(QStringLiteral("character_captain"));
    sceneRevision = QStringLiteral("2"); Refresh(dialog);
    Check(animation->SelectedId().isEmpty() && composer->Character()->SelectedId().isEmpty() && route->Table()->rowCount() == 0,
        "same scene name with changed scene revision clears old choices and route plan");
    LoadResources(dialog);
    for (Mode resourceFailure : {Mode::ResourceMalformed, Mode::ResourceOffsetMismatch, Mode::ResourceOldScene}) {
        mode = resourceFailure; sceneRevision = QString::number(sceneRevision.toInt() + 1); Refresh(dialog);
        Check(animation->ResourceCount() == 0 && composer->Character()->ResourceCount() == 0,
            "malformed offset mismatched or old scene catalog cannot populate current resource choices");
        mode = Mode::Normal; Refresh(dialog); LoadResources(dialog);
        Check(animation->ResourceCount() == 130 && composer->Character()->ResourceCount() == 2,
            "valid bounded catalog pages recover after rejected directory response");
    }
    mode = Mode::ResourceRevisionChange; revisionSwitched = false;
    const int revisionOffsetStart = resourceOffsets[QStringLiteral("animation")].size();
    Item<QPushButton>(dialog, "directorRefreshResources")->click(); Pump();
    Refresh(dialog);
    animation->SelectId(QStringLiteral("act_idle"));
    Check(animation->SelectedId() == QStringLiteral("act_idle"), "first catalog revision can be selected before later page arrives");
    bool sawRevisionClear = false;
    for (int round = 0; round < 8; ++round) {
        Refresh(dialog);
        if (revisionSwitched && animation->ResourceCount() == 0 && animation->SelectedId().isEmpty()) sawRevisionClear = true;
    }
    const auto revisionOffsets = resourceOffsets[QStringLiteral("animation")].mid(revisionOffsetStart);
    Check(revisionSwitched && sawRevisionClear && revisionOffsets.count(0) >= 2 && animation->ResourceCount() == 130 && animation->SelectedId() == QStringLiteral("act_idle"),
        "changed revision clears unconfirmed selection then restores exact id only after catalog restarts at zero");
    mode = Mode::Normal; LoadResources(dialog);
    objects->setCurrentIndex(1); FinishResources(dialog); animation->SelectId(QStringLiteral("anim_bird_idle"));
    const int sceneSelectionPageStart = resourceTargets[QStringLiteral("animation")].size();
    includeSceneSelection = true; nativeSceneSelection = object4; Refresh(dialog);
    Check(objects->currentData().toString() == object4 && animation->SelectedId().isEmpty() && !playAnimation->isEnabled(),
        "changed viewport selected character switches control object and clears earlier skeleton animation");
    Check(resourceTargets[QStringLiteral("animation")].mid(sceneSelectionPageStart).contains(object4),
        "viewport selection change reloads directory for exact newly selected target");
    nativeSceneSelection = object5; Refresh(dialog);
    Check(objects->currentData().toString() == object5, "viewport character A to B switches controlled object");
    objects->setCurrentIndex(1); Refresh(dialog); Refresh(dialog);
    Check(objects->currentData().toString() == object1, "repeated unchanged viewport selection does not override manual control dropdown choice");
    nativeSceneSelection.clear(); Refresh(dialog);
    Check(objects->currentData().toString() == object1, "empty viewport selection preserves manual control dropdown");
    nativeSceneSelection = object5; Refresh(dialog);
    Check(objects->currentData().toString() == object5, "empty viewport selection permits same character to trigger selection again");
    objects->setCurrentIndex(1); nativeSceneSelection = QStringLiteral("99999999999999999999999999999999"); Refresh(dialog);
    Check(objects->currentData().toString() == object1 && add->isEnabled(), "deleted or unknown viewport object id is ignored without breaking snapshot connection");
    nativeSceneSelection = object4; Refresh(dialog);
    Check(objects->currentData().toString() == object4, "valid viewport selection recovers after unknown object id");
    mode = Mode::RemovedCharacter; Refresh(dialog);
    Check(objects->currentIndex() == 0 && add->isEnabled(), "removed selected character id cannot select another row or invalidate live connection");
    mode = Mode::Normal; Refresh(dialog);
    Check(objects->currentData().toString() == object4, "same viewport id can be selected after removed object returns");
    objects->setCurrentIndex(1); sceneRevision = QString::number(sceneRevision.toInt() + 1); Refresh(dialog);
    Check(objects->currentData().toString() == object4, "new scene generation clears viewport selection tracking even for repeated object id");
    includeSceneSelection = false; nativeSceneSelection.clear(); objects->setCurrentIndex(1); Refresh(dialog);
    Check(objects->currentData().toString() == object1 && add->isEnabled(), "schema2 snapshot without optional selected_object_id remains compatible");
    for (Mode failure : {Mode::TransportFail, Mode::BadJson, Mode::NoNul, Mode::OldSchema, Mode::WrongAction,
         Mode::InvalidId, Mode::InvalidKind, Mode::InvalidOwned, Mode::InvalidState, Mode::TooManyCommands, Mode::InvalidSelectedId, Mode::InvalidSelectedType}) {
        mode = failure; const int before = requests[QStringLiteral("director_status")]; Refresh(dialog);
        Check(requests[QStringLiteral("director_status")] == before + 1 && !add->isEnabled(),
            "invalid transport/schema/snapshot fails closed once");
        mode = Mode::Normal; Refresh(dialog); Check(add->isEnabled(), "explicit valid refresh recovers");
    }
    mode = Mode::BackendError; model->setText(QStringLiteral("unknown"));
    const int beforeBackend = requests[QStringLiteral("director_add_prefab")]; add->click();
    Check(requests[QStringLiteral("director_add_prefab")] == beforeBackend + 1 &&
        report->toPlainText().contains(QStringLiteral("backend rejected")), "business rejection visible without retry");
    mode = Mode::BadAck; add->click(); Check(!add->isEnabled(), "nonqueued command acknowledgement rejected");
    mode = Mode::Normal; Refresh(dialog);
    timer->start();
    Check(timer->interval() == 400 && timer->isActive(), "400ms visible snapshot poll");
    const int beforePoll = requests[QStringLiteral("director_status")];
    Check(QMetaObject::invokeMethod(timer, "timeout", Qt::DirectConnection), "offscreen timer signal callable");
    Check(requests[QStringLiteral("director_status")] == beforePoll + 1, "visible timer reads snapshot only");
    model->setText(QStringLiteral("crow")); fixtureName = QStringLiteral("crow");
    LoadResources(dialog); animation->SelectId(QStringLiteral("anim_bird_idle"));
    Item<QDoubleSpinBox>(dialog, "directorAnimationSpeed")->setValue(1);
    Item<QCheckBox>(dialog, "directorAnimationLoop")->setChecked(true);
    Item<QLineEdit>(dialog, "directorSoundAsset")->setText(QStringLiteral("forest"));
    Item<QDoubleSpinBox>(dialog, "directorCameraDx")->setValue(3);
    Item<QDoubleSpinBox>(dialog, "directorCameraDy")->setValue(0);
    Item<QDoubleSpinBox>(dialog, "directorCameraDz")->setValue(0);
    Item<QDoubleSpinBox>(dialog, "directorCameraDuration")->setValue(3);
    history = QJsonArray{Command("applied", "preview command applied (mock)")}; Refresh(dialog);
    if (argc > 1) Check(dialog->grab().save(QString::fromLocal8Bit(argv[1])), "own offscreen fixture image saved");
    dialog->close(); Check(!timer->isActive(), "hidden panel polling stopped");
    const int hiddenPoll = requests[QStringLiteral("director_status")];
    QMetaObject::invokeMethod(timer, "timeout", Qt::DirectConnection);
    Check(requests[QStringLiteral("director_status")] == hiddenPoll, "hidden panel issues no status calls");
    Check(BAR_PanelShow() == 1, "closed panel reopens"); Pump(); Check(Dialog() == dialog && timer->isActive(), "reopen reuses and resumes");
    QPointer<QDialog> previous(dialog);
    Check(BAR_PanelConfigure(Data) == 1 && BAR_PanelShow() == 1, "new generation configured"); Pump();
    Check(!previous && Dialog(), "new generation replaces old dialog");
    dialog = Dialog(); mode = Mode::ReentrantShutdown; Refresh(dialog);
    Check(!Dialog() && BAR_PanelShow() == 0, "reentrant callback shutdown safe no stale response");
    mode = Mode::Normal; Check(BAR_PanelConfigure(Data) == 1 && BAR_PanelShow() == 1, "restart after shutdown"); Pump();
    Check(Dialog(), "dialog restored after explicit configure");
    Stop(); Check(!Dialog() && BAR_PanelShow() == 0, "shutdown revokes and deletes");
    auto* transient = new QMainWindow; Setup(*transient);
    Check(bar_menu_testing::InitializeForWindow(transient, Log, Open) == 1, "new owner fixture queued"); Pump();
    Check(BAR_PanelConfigure(Data) == 1 && BAR_PanelShow() == 1, "new owner panel queued"); Pump();
    ownerToDelete = transient; mode = Mode::DeleteOwner; Refresh(Dialog());
    Check(!Dialog() && !ownerToDelete, "owner destruction during data callback guarded");
    BAR_PanelShutdown(); BAR_MenuShutdown(); Pump();
    Check(!GetModuleHandleW(L"TaleWorlds.Native.dll"), "Native never loaded or executed");
    std::printf("DirectorPanelTests: %d checks passed (Qt %s, offscreen, queue mock only).\n", checks, qVersion());
    return 0;
}
