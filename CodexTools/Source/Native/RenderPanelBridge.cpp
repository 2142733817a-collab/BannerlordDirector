#include "RenderPanelBridge.h"
#include "RenderMenuBridge.h"
#include "ResourcePicker.h"
#include "CharacterComposerWidget.h"
#include "RoutePlannerWidget.h"
#include <QtWidgets/QTabWidget>
#include <QtCore/QMap>
#include <QtCore/QCoreApplication>
#include <QtCore/QJsonArray>
#include <QtCore/QJsonDocument>
#include <QtCore/QJsonObject>
#include <QtCore/QJsonParseError>
#include <QtCore/QMetaObject>
#include <QtCore/QPointer>
#include <QtCore/QSignalBlocker>
#include <QtCore/QTimer>
#include <QtGui/QHideEvent>
#include <QtGui/QShowEvent>
#include <QtWidgets/QCheckBox>
#include <QtWidgets/QComboBox>
#include <QtWidgets/QDialog>
#include <QtWidgets/QDoubleSpinBox>
#include <QtWidgets/QGridLayout>
#include <QtWidgets/QGroupBox>
#include <QtWidgets/QHBoxLayout>
#include <QtWidgets/QLabel>
#include <QtWidgets/QLineEdit>
#include <QtWidgets/QMainWindow>
#include <QtWidgets/QPlainTextEdit>
#include <QtWidgets/QPushButton>
#include <QtWidgets/QVBoxLayout>
#include <algorithm>
#include <atomic>
#include <mutex>
#include <stdexcept>
#include <vector>

namespace {
std::recursive_mutex g_dataMutex;
BAR_PanelDataCallback g_data = nullptr;
std::atomic<std::uint64_t> g_generation{0};
std::atomic<bool> g_configured{false};
constexpr int PollIntervalMs = 400;
constexpr int MaxObjects = 256;
constexpr int MaxCommands = 16;
constexpr int SkeletonRole = Qt::UserRole + 1;
constexpr int RoutePlayingRole = Qt::UserRole + 2;
constexpr int RouteMessageRole = Qt::UserRole + 3;

void Need(bool value);
int Integer(const QJsonObject& object, const char* name, int maxValue = 100000) {
    const auto value = object.value(QLatin1String(name)); Need(value.isDouble());
    const double number = value.toDouble(); Need(number >= 0 && number <= maxValue && number == static_cast<int>(number));
    return static_cast<int>(number);
}
QString Text(const wchar_t* value) { return QString::fromWCharArray(value); }
void Need(bool value) { if (!value) throw std::runtime_error("invalid director response"); }
QString String(const QJsonObject& object, const char* name, int limit = 4096) {
    const QJsonValue value = object.value(QLatin1String(name));
    Need(value.isString());
    const QString text = value.toString();
    Need(text.size() <= limit && !text.contains(QChar(0)));
    return text;
}
bool Boolean(const QJsonObject& object, const char* name) {
    const QJsonValue value = object.value(QLatin1String(name));
    Need(value.isBool()); return value.toBool();
}
bool Identifier(const QString& id) {
    if (id.size() != 32) return false;
    for (QChar c : id) {
        const auto u = c.unicode();
        if (!((u >= '0' && u <= '9') || (u >= 'a' && u <= 'f') || (u >= 'A' && u <= 'F')))
            return false;
    }
    return true;
}
QStringList Errors(const QJsonObject& object) {
    const auto value = object.value(QStringLiteral("errors"));
    Need(value.isArray()); const auto array = value.toArray(); Need(array.size() <= 16);
    QStringList lines;
    for (const auto& item : array) {
        Need(item.isString() && item.toString().size() <= 4096 && !item.toString().contains(QChar(0)));
        lines.append(item.toString());
    }
    return lines;
}
QString Message(const QJsonObject& response) {
    QStringList lines;
    const QString message = String(response, "message");
    if (!message.isEmpty()) lines.append(message);
    lines.append(Errors(response));
    return lines.join(QLatin1Char('\n'));
}
bool KnownAction(const QString& action) {
    return action == QStringLiteral("director_status") || action == QStringLiteral("director_add_prefab") ||
        action == QStringLiteral("director_add_mesh") || action == QStringLiteral("director_bind_entity") ||
        action == QStringLiteral("director_play_animation") ||
        action == QStringLiteral("director_stop_animation") || action == QStringLiteral("director_play_sound") ||
        action == QStringLiteral("director_create_character") || action == QStringLiteral("director_play_route") ||
        action == QStringLiteral("director_stop_route") || action == QStringLiteral("director_refresh_resources") ||
        action == QStringLiteral("director_stop_sound") || action == QStringLiteral("director_camera_play") ||
        action == QStringLiteral("director_camera_stop") || action == QStringLiteral("director_clear");
}

// Read managed snapshots or queue commands only. Never execute engine APIs on
// Qt's GUI thread. Every user command is sent once, with no transport retry.
bool Request(std::uint64_t generation, const QJsonObject& request,
    QJsonObject& response, QString& failure) {
    const QString json = QString::fromUtf8(QJsonDocument(request).toJson(QJsonDocument::Compact));
    if (json.size() + 1 > BAR_PanelMaxRequestChars) {
        failure = Text(L"请求过大，未执行操作。"); return false;
    }
    std::vector<wchar_t> output(BAR_PanelResponseCapacity, static_cast<wchar_t>(0xFFFF));
    const std::wstring input = json.toStdWString();
    int delivered = 0;
    {
        std::lock_guard<std::recursive_mutex> lock(g_dataMutex);
        if (!g_data || !g_configured.load() || g_generation.load() != generation || BAR_MenuGetStatus() != 2) {
            failure = Text(L"编排接口已关闭，未执行操作。"); return false;
        }
        try { delivered = g_data(input.c_str(), output.data(), BAR_PanelResponseCapacity); }
        catch (...) { delivered = 0; }
    }
    if (g_generation.load() != generation || !g_configured.load() || BAR_MenuGetStatus() != 2) {
        failure = Text(L"编排接口已关闭，忽略过期响应。"); return false;
    }
    const auto end = std::find(output.begin(), output.end(), L'\0');
    if (delivered != 1 || end == output.end()) {
        failure = Text(L"响应不完整；命令不会自动重试。"); return false;
    }
    const int length = static_cast<int>(std::distance(output.begin(), end));
    QJsonParseError error{};
    const auto document = QJsonDocument::fromJson(QString::fromWCharArray(output.data(), length).toUtf8(), &error);
    if (error.error != QJsonParseError::NoError || !document.isObject()) {
        failure = Text(L"响应不是有效 JSON，未应用结果。"); return false;
    }
    response = document.object();
    try {
        Need(response.value(QStringLiteral("schema_version")).isDouble() &&
            response.value(QStringLiteral("schema_version")).toDouble() == 2);
        Boolean(response, "ok");
        Need(String(response, "action", 64) == request.value(QStringLiteral("action")).toString());
        Message(response);
    } catch (...) { failure = Text(L"编排响应字段不合法，未应用结果。"); return false; }
    return true;
}

class DirectorDialog;
QPointer<DirectorDialog> g_dialog; // Qt GUI-thread access only.

class DirectorDialog final : public QDialog {
public:
    DirectorDialog(QMainWindow* owner, std::uint64_t generation)
        : QDialog(owner), generation_(generation) {
        setObjectName(QStringLiteral("BannerlordAnimationRender.Panel"));
        setWindowTitle(Text(L"动画编排"));
        setModal(false); setAttribute(Qt::WA_DeleteOnClose, false);
        setAttribute(Qt::WA_WindowPropagation, true); setStyle(owner->style());
        resize(860, 720); setMinimumSize(680, 580);
        auto* layout = new QVBoxLayout(this);
        auto* statusRow = new QHBoxLayout;
        connection_ = new QLabel(Text(L"打开关卡后自动连接；选择人物与装备即可创建。"), this);
        connection_->setObjectName(QStringLiteral("directorConnection")); connection_->setWordWrap(true);
        auto* refresh = Button(L"刷新状态", "directorRefresh", this);
        statusRow->addWidget(connection_, 1); statusRow->addWidget(refresh); layout->addLayout(statusRow);

        auto* refreshResources = Button(L"刷新资源", "directorRefreshResources", this);
        statusRow->addWidget(refreshResources);
        resourceStatus_ = new QLabel(Text(L"连接场景后自动读取人物、装备、动作和原版路径。"), this);
        resourceStatus_->setObjectName(QStringLiteral("directorResourceStatus")); resourceStatus_->setWordWrap(true); layout->addWidget(resourceStatus_);
        auto* tabs = new QTabWidget(this); tabs->setObjectName(QStringLiteral("directorTabs"));
        auto* characterTab = new QWidget(tabs); auto* characterLayout = new QVBoxLayout(characterTab);
        composer_ = new bar_resources::CharacterComposerWidget(characterTab); characterLayout->addWidget(composer_); characterLayout->addStretch();
        auto* actionsTab = new QWidget(tabs); auto* actionsLayout = new QVBoxLayout(actionsTab);
        auto* modelsTab = new QWidget(tabs); auto* modelsLayout = new QVBoxLayout(modelsTab);
        auto* cameraTab = new QWidget(tabs); auto* cameraLayout = new QVBoxLayout(cameraTab);
        tabs->addTab(characterTab, Text(L"人物与装备")); tabs->addTab(actionsTab, Text(L"动作与路线"));
        tabs->addTab(modelsTab, Text(L"其他模型与声音")); tabs->addTab(cameraTab, Text(L"镜头"));
        auto* models = new QGroupBox(Text(L"模型与编排对象"), this);
        auto* modelGrid = new QGridLayout(models);
        modelAsset_ = Asset("directorModelAsset", models);
        modelAsset_->setPlaceholderText(Text(L"Prefab / Mesh 资源名，或现有实体的精确名称"));
        addPrefab_ = Button(L"添加 Prefab", "directorAddPrefab", models);
        addMesh_ = Button(L"添加 Mesh", "directorAddMesh", models);
        bindEntity_ = Button(L"绑定场景实体", "directorBindEntity", models);
        bindEntity_->setToolTip(Text(L"输入现有实体的精确名称；仅唯一同名实体可绑定，原实体不会被删除。"));
        objects_ = new QComboBox(models); objects_->setObjectName(QStringLiteral("directorObjects"));
        objects_->addItem(Text(L"请选择编排对象…"));
        clear_ = Button(L"清理本 Mod 对象", "directorClear", models);
        clear_->setToolTip(Text(L"删除本 Mod 创建的对象；已绑定场景实体仅取消控制，不删除原实体。"));
        modelGrid->addWidget(modelAsset_, 0, 0, 1, 2); modelGrid->addWidget(addPrefab_, 0, 2); modelGrid->addWidget(addMesh_, 0, 3);
        modelGrid->addWidget(bindEntity_, 0, 4);
        auto* objectRow = new QHBoxLayout; objectRow->addWidget(new QLabel(Text(L"控制对象"), this));
        objectRow->addWidget(objects_, 1); objectRow->addWidget(clear_); layout->addLayout(objectRow);
        layout->addWidget(tabs, 2); modelsLayout->addWidget(models);

        auto* animations = new QGroupBox(Text(L"动作"), this);
        auto* animationGrid = new QGridLayout(animations);
        animationAsset_ = new bar_resources::ResourcePicker("directorAnimationAsset", animations);
        animationAsset_->lineEdit()->setPlaceholderText(Text(L"展开选择动作；也可输入名称的一部分筛选"));
        animationAsset_->setToolTip(Text(L"动作必须匹配目标骨骼；此面板无法预先确认任意动作的兼容性。"));
        speed_ = Number("directorAnimationSpeed", 0.05, 10, 1, animations);
        loop_ = new QCheckBox(Text(L"循环"), animations); loop_->setObjectName(QStringLiteral("directorAnimationLoop")); loop_->setChecked(true);
        playAnimation_ = Button(L"应用到所选对象", "directorPlayAnimation", animations);
        stopAnimation_ = Button(L"停止动作", "directorStopAnimation", animations);
        animationGrid->addWidget(animationAsset_, 0, 0, 1, 4);
        animationGrid->addWidget(new QLabel(Text(L"速度"), animations), 1, 0); animationGrid->addWidget(speed_, 1, 1);
        animationGrid->addWidget(loop_, 1, 2); animationGrid->addWidget(playAnimation_, 1, 3); animationGrid->addWidget(stopAnimation_, 1, 4);
        actionsLayout->addWidget(animations);
        route_ = new bar_resources::RoutePlannerWidget(actionsTab); actionsLayout->addWidget(route_); actionsLayout->addStretch();

        auto* sounds = new QGroupBox(Text(L"声音"), this);
        auto* soundRow = new QHBoxLayout(sounds);
        soundAsset_ = Asset("directorSoundAsset", sounds); soundAsset_->setPlaceholderText(Text(L"输入声音 Event 名"));
        playSound_ = Button(L"播放", "directorPlaySound", sounds); stopSound_ = Button(L"停止", "directorStopSound", sounds);
        soundRow->addWidget(soundAsset_, 1); soundRow->addWidget(playSound_); soundRow->addWidget(stopSound_); modelsLayout->addWidget(sounds); modelsLayout->addStretch();

        auto* camera = new QGroupBox(Text(L"镜头平移预览"), this);
        auto* cameraGrid = new QGridLayout(camera);
        auto* cameraNotice = new QLabel(Text(L"以当前视口为起点，按世界轴平移（单位：游戏米）；停止后保持当前位置。"), camera);
        cameraNotice->setWordWrap(true); cameraGrid->addWidget(cameraNotice, 0, 0, 1, 8);
        dx_ = Number("directorCameraDx", -1000, 1000, 0, camera);
        dy_ = Number("directorCameraDy", -1000, 1000, 0, camera);
        dz_ = Number("directorCameraDz", -1000, 1000, 0, camera);
        duration_ = Number("directorCameraDuration", 0.1, 120, 3, camera);
        AddField(cameraGrid, L"世界 X 位移", dx_, 1, 0); AddField(cameraGrid, L"世界 Y 位移", dy_, 1, 2);
        AddField(cameraGrid, L"世界 Z 位移", dz_, 1, 4); AddField(cameraGrid, L"时长（秒）", duration_, 1, 6);
        playCamera_ = Button(L"预览平移", "directorCameraPlay", camera); stopCamera_ = Button(L"停止平移", "directorCameraStop", camera);
        cameraGrid->addWidget(playCamera_, 2, 6); cameraGrid->addWidget(stopCamera_, 2, 7); cameraLayout->addWidget(camera); cameraLayout->addStretch();

        playback_ = new QLabel(this); playback_->setObjectName(QStringLiteral("directorPlaybackState")); layout->addWidget(playback_);
        report_ = new QPlainTextEdit(this); report_->setObjectName(QStringLiteral("directorReport"));
        report_->setReadOnly(true); report_->setMaximumBlockCount(100); layout->addWidget(report_, 1);
        auto* close = Button(L"关闭", "closePanel", this);
        close->setToolTip(Text(L"关闭面板不会停止已启动的预览；重新打开后可使用停止按钮。"));
        auto* bottom = new QHBoxLayout; bottom->addStretch(); bottom->addWidget(close); layout->addLayout(bottom);
        QObject::connect(close, &QPushButton::clicked, this, [this] { this->close(); });
        QObject::connect(refresh, &QPushButton::clicked, this, [this] { Safe([this] { RefreshStatus(); }); });
        QObject::connect(objects_, QOverload<int>::of(&QComboBox::currentIndexChanged), this, [this] { RefreshAnimationTarget(); UpdateButtons(); });
        QObject::connect(route_->PathPicker(), QOverload<int>::of(&QComboBox::currentIndexChanged), this, [this] { UpdateButtons(); });
        QObject::connect(route_->PathPicker()->lineEdit(), &QLineEdit::textChanged, this, [this] { UpdateButtons(); });
        QObject::connect(addPrefab_, &QPushButton::clicked, this, [this] { Safe([this] { AddModel("director_add_prefab"); }); });
        QObject::connect(addMesh_, &QPushButton::clicked, this, [this] { Safe([this] { AddModel("director_add_mesh"); }); });
        QObject::connect(bindEntity_, &QPushButton::clicked, this, [this] { Safe([this] { AddModel("director_bind_entity"); }); });
        QObject::connect(composer_->CreateButton(), &QPushButton::clicked, this, [this] { Safe([this] { CreateCharacter(); }); });
        QObject::connect(composer_->Character(), QOverload<int>::of(&QComboBox::currentIndexChanged), this, [this] {
            composer_->SetSkeleton(characterSkeletons_.value(composer_->Character()->SelectedId())); UpdateButtons();
        });
        QObject::connect(composer_->Character()->lineEdit(), &QLineEdit::textChanged, this, [this] { UpdateButtons(); });
        QObject::connect(animationAsset_->lineEdit(), &QLineEdit::textChanged, this, [this] { UpdateButtons(); });
        QObject::connect(route_->PlayButton(), &QPushButton::clicked, this, [this] { Safe([this] {
            const QString target = Target(); if (target.isEmpty()) return;
            QJsonArray steps;
            try { steps = route_->Plan(); } catch (const std::exception& ex) { report_->setPlainText(QString::fromUtf8(ex.what())); return; }
            Submit("director_play_route", {{QStringLiteral("target_id"), target}, {QStringLiteral("path"), route_->PathPicker()->SelectedId()}, {QStringLiteral("steps"), steps}});
        }); });
        QObject::connect(route_->StopButton(), &QPushButton::clicked, this, [this] { Safe([this] {
            const QString target = Target(); if (!target.isEmpty()) Submit("director_stop_route", {{QStringLiteral("target_id"), target}});
        }); });
        QObject::connect(refreshResources, &QPushButton::clicked, this, [this] { Safe([this] { catalogs_.clear(); catalogCursor_ = 0; Submit("director_refresh_resources"); }); });
        QObject::connect(playAnimation_, &QPushButton::clicked, this, [this] { Safe([this] { PlayAnimation(); }); });
        QObject::connect(stopAnimation_, &QPushButton::clicked, this, [this] { Safe([this] { StopAnimation(); }); });
        QObject::connect(playSound_, &QPushButton::clicked, this, [this] { Safe([this] { PlaySound(); }); });
        QObject::connect(stopSound_, &QPushButton::clicked, this, [this] { Safe([this] { Submit("director_stop_sound"); }); });
        QObject::connect(playCamera_, &QPushButton::clicked, this, [this] { Safe([this] { PlayCamera(); }); });
        QObject::connect(stopCamera_, &QPushButton::clicked, this, [this] { Safe([this] { Submit("director_camera_stop"); }); });
        QObject::connect(clear_, &QPushButton::clicked, this, [this] { Safe([this] { Submit("director_clear"); }); });
        timer_.setParent(this); timer_.setInterval(PollIntervalMs); timer_.setObjectName(QStringLiteral("directorStatusTimer"));
        QObject::connect(&timer_, &QTimer::timeout, this, [this] {
            if (isVisible()) Safe([this] { RefreshStatus(); }); else timer_.stop();
        });
        UpdateButtons();
    }
    std::uint64_t Generation() const { return generation_; }

protected:
    void showEvent(QShowEvent* event) override {
        QDialog::showEvent(event); timer_.start();
        // Do not invoke a reentrant managed callback inside QWidget::show.
        // QObject receiver ownership cancels this work if the dialog is removed.
        QMetaObject::invokeMethod(this, [this] {
            if (isVisible()) Safe([this] { RefreshStatus(); });
        }, Qt::QueuedConnection);
    }
    void hideEvent(QHideEvent* event) override { timer_.stop(); QDialog::hideEvent(event); }

private:
    template<typename F> void Safe(F operation) noexcept {
        const QPointer<DirectorDialog> alive(this);
        try { if (Current()) operation(); }
        catch (...) {
            if (alive && alive->Current()) {
                connected_ = false; connection_->setText(Text(L"编排响应不合法，等待重新连接。"));
                report_->setPlainText(Text(L"响应字段不合法或操作失败；命令不会自动重试。")); UpdateButtons();
            }
        }
    }
    bool Current() const {
        return g_configured.load() && generation_ == g_generation.load() &&
            BAR_MenuGetStatus() == 2 && bar_menu::VerifiedMainWindow() == parentWidget();
    }
    static QPushButton* Button(const wchar_t* title, const char* name, QWidget* parent) {
        auto* button = new QPushButton(Text(title), parent); button->setObjectName(QLatin1String(name)); return button;
    }
    static QLineEdit* Asset(const char* name, QWidget* parent) {
        auto* field = new QLineEdit(parent); field->setObjectName(QLatin1String(name)); field->setMaxLength(256); return field;
    }
    static QDoubleSpinBox* Number(const char* name, double minimum, double maximum, double initial, QWidget* parent) {
        auto* spin = new QDoubleSpinBox(parent); spin->setObjectName(QLatin1String(name));
        spin->setRange(minimum, maximum); spin->setDecimals(3); spin->setSingleStep(0.1); spin->setValue(initial); return spin;
    }
    static void AddField(QGridLayout* grid, const wchar_t* title, QWidget* field, int row, int column) {
        grid->addWidget(new QLabel(Text(title), field->parentWidget()), row, column); grid->addWidget(field, row, column + 1);
    }
    void UpdateButtons() {
        const bool ready = Current() && connected_;
        const bool skeleton = objects_->currentIndex() > 0 && objects_->currentData(SkeletonRole).toBool();
        for (QPushButton* button : {addPrefab_, addMesh_, bindEntity_, clear_, playSound_, stopSound_, playCamera_, stopCamera_}) button->setEnabled(ready);
        playAnimation_->setEnabled(ready && skeleton && !animationAsset_->SelectedId().isEmpty()); stopAnimation_->setEnabled(ready && skeleton);
        composer_->CreateButton()->setEnabled(ready && !composer_->Character()->SelectedId().isEmpty());
        route_->PlayButton()->setEnabled(ready && skeleton && !route_->PathPicker()->SelectedId().isEmpty()); route_->StopButton()->setEnabled(ready && skeleton);
        const QString routeMessage = objects_->currentData(RouteMessageRole).toString();
        playback_->setText(playbackSummary_ + (routeMessage.isEmpty() ? QString() : QStringLiteral("\n") + Text(L"所选对象：") + routeMessage));
    }
    bool Call(QJsonObject request, QJsonObject& response) {
        const QPointer<DirectorDialog> alive(this);
        request.insert(QStringLiteral("schema_version"), 2);
        QString failure;
        const bool delivered = Request(generation_, request, response, failure);
        if (!alive || !alive->Current()) return false;
        if (!delivered) {
            connected_ = false; connection_->setText(Text(L"编排接口暂不可用。"));
            report_->setPlainText(failure); UpdateButtons(); return false;
        }
        if (!Boolean(response, "ok")) { report_->setPlainText(Message(response)); return false; }
        return true;
    }
    void RefreshStatus() {
        const QPointer<DirectorDialog> alive(this);
        QJsonObject response;
        if (!Call({{QStringLiteral("action"), QStringLiteral("director_status")}}, response)) {
            if (alive && alive->Current()) { connected_ = false; UpdateButtons(); }
            return;
        }
        const bool connected = Boolean(response, "connected");
        const QString connectionMessage = String(response, "connection_message");
        const QString scene = String(response, "scene_name", 256);
        const QString sceneRevision = String(response, "scene_revision", 32);
        const auto sceneSelectedValue = response.value(QStringLiteral("selected_object_id"));
        const QString sceneSelectedId = sceneSelectedValue.isUndefined() || sceneSelectedValue.isNull()
            ? QString() : String(response, "selected_object_id", 32);
        Need(sceneSelectedId.isEmpty() || Identifier(sceneSelectedId));
        const bool cameraPlaying = Boolean(response, "camera_playing"), soundPlaying = Boolean(response, "sound_playing");
        const auto objectsValue = response.value(QStringLiteral("objects"));
        Need(objectsValue.isArray()); const auto objectArray = objectsValue.toArray(); Need(objectArray.size() <= MaxObjects);
        struct Object { QString id; QString name; QString kind; bool skeleton; bool owned; bool routePlaying; QString routeMessage; };
        std::vector<Object> objects; QStringList objectIds;
        for (const auto& item : objectArray) {
            Need(item.isObject()); const auto object = item.toObject();
            Object value{String(object, "id", 32), String(object, "name", 256), String(object, "kind", 16),
                Boolean(object, "has_skeleton"), Boolean(object, "owned"), Boolean(object, "route_playing"), String(object, "route_message", 512)};
            Need(Identifier(value.id) && !objectIds.contains(value.id, Qt::CaseInsensitive));
            Need(value.kind == QStringLiteral("character") || value.kind == QStringLiteral("prefab") || value.kind == QStringLiteral("mesh") || value.kind == QStringLiteral("scene_entity"));
            objectIds.append(value.id); objects.push_back(value);
        }
        const auto commandsValue = response.value(QStringLiteral("commands"));
        Need(commandsValue.isArray()); const auto commands = commandsValue.toArray(); Need(commands.size() <= MaxCommands);
        QStringList commandLines, commandIds;
        for (const auto& item : commands) {
            Need(item.isObject()); const auto command = item.toObject();
            const QString id = String(command, "id", 32), action = String(command, "action", 64);
            const QString state = String(command, "state", 16), message = String(command, "message");
            Need(Identifier(id) && !commandIds.contains(id, Qt::CaseInsensitive) && KnownAction(action)); commandIds.append(id);
            Need(state == QStringLiteral("queued") || state == QStringLiteral("applied") || state == QStringLiteral("failed"));
            const QString label = state == QStringLiteral("queued") ? Text(L"等待执行") : state == QStringLiteral("applied") ? Text(L"已执行") : Text(L"失败");
            commandLines.append(label + QStringLiteral(" · ") + message);
        }
        // Parse the complete snapshot before changing any visible state.
        if (sceneName_ != scene || sceneRevision_ != sceneRevision || !connected) { ResetCatalogs(); sceneName_ = scene; sceneRevision_ = sceneRevision; }
        QString selection = objects_->currentData().toString();
        const bool selectedExists = connected && !sceneSelectedId.isEmpty() && objectIds.contains(sceneSelectedId, Qt::CaseInsensitive);
        if (!selectedExists) lastSceneSelectedId_.clear();
        else {
            // Follow a changed viewport selection once. A repeated scene tick
            // must not override a deliberate manual control-object choice.
            if (sceneSelectedId.compare(lastSceneSelectedId_, Qt::CaseInsensitive) != 0) selection = sceneSelectedId;
            lastSceneSelectedId_ = sceneSelectedId;
        }
        QSignalBlocker block(objects_);
        objects_->clear(); objects_->addItem(Text(L"请选择编排对象…")); int selected = 0;
        for (const auto& object : objects) {
            const QString ownership = object.owned ? Text(L"本 Mod 创建") : Text(L"已绑定");
            objects_->addItem(object.name + QStringLiteral(" [") + ownership + QLatin1Char(']'), object.id);
            objects_->setItemData(objects_->count() - 1, object.skeleton, SkeletonRole);
            objects_->setItemData(objects_->count() - 1, object.routePlaying, RoutePlayingRole);
            objects_->setItemData(objects_->count() - 1, object.routeMessage, RouteMessageRole);
            if (object.id.compare(selection, Qt::CaseInsensitive) == 0) selected = objects_->count() - 1;
        }
        objects_->setCurrentIndex(selected); connected_ = connected;
        RefreshAnimationTarget();
        connection_->setText((connected ? Text(L"已连接") : Text(L"未连接")) +
            (scene.isEmpty() ? QString() : QStringLiteral(" · ") + scene) + QStringLiteral("\n") + connectionMessage);
        playbackSummary_ = Text(L"镜头：") + (cameraPlaying ? Text(L"平移中") : Text(L"已停止")) +
            Text(L"    声音：") + (soundPlaying ? Text(L"播放中") : Text(L"已停止"));
        const QString history = commandLines.join(QLatin1Char('\n'));
        if (history != lastHistory_) {
            lastHistory_ = history;
            if (!history.isEmpty()) report_->setPlainText(history);
        }
        UpdateButtons();
        if (connected_) RefreshCatalogs();
    }
    bool ValidAsset(QLineEdit* field, QString& asset) {
        asset = field->text().trimmed();
        if (asset.isEmpty() || asset.size() > 256) { report_->setPlainText(Text(L"请输入资源名。")); return false; }
        for (QChar c : asset) if (c.category() == QChar::Other_Control) {
            report_->setPlainText(Text(L"资源名不能包含控制字符。")); return false;
        }
        return true;
    }
    QString Target() const {
        if (objects_->currentIndex() <= 0 || !objects_->currentData(SkeletonRole).toBool()) return QString();
        const QString id = objects_->currentData().toString(); return Identifier(id) ? id : QString();
    }
    void Submit(const char* action, QJsonObject fields = {}) {
        if (!connected_) { report_->setPlainText(Text(L"请先打开关卡，等待动画编排自动连接。")); return; }
        fields.insert(QStringLiteral("action"), QLatin1String(action));
        QJsonObject response;
        if (!Call(fields, response)) return;
        Need(String(response, "state", 16) == QStringLiteral("queued"));
        Need(Identifier(String(response, "command_id", 32)));
        report_->setPlainText(Text(L"已提交，等待编辑器执行。\n") + Message(response));
    }
    void AddModel(const char* action) {
        QString asset; if (ValidAsset(modelAsset_, asset)) Submit(action, {{QStringLiteral("asset"), asset}});
    }
    void PlayAnimation() {
        const QString target = Target(); if (target.isEmpty()) return;
        QString asset = animationAsset_->SelectedId(); if (asset.isEmpty()) { report_->setPlainText(Text(L"请从动作列表选择一个动作。")); return; }
        Submit("director_play_animation", {{QStringLiteral("target_id"), target}, {QStringLiteral("asset"), asset},
            {QStringLiteral("speed"), speed_->value()}, {QStringLiteral("loop"), loop_->isChecked()}});
    }
    void StopAnimation() {
        const QString target = Target(); if (!target.isEmpty()) Submit("director_stop_animation", {{QStringLiteral("target_id"), target}});
    }
    void PlaySound() { QString asset; if (ValidAsset(soundAsset_, asset)) Submit("director_play_sound", {{QStringLiteral("asset"), asset}}); }
    void PlayCamera() {
        Submit("director_camera_play", {{QStringLiteral("dx"), dx_->value()}, {QStringLiteral("dy"), dy_->value()},
            {QStringLiteral("dz"), dz_->value()}, {QStringLiteral("duration"), duration_->value()}});
    }

    void CreateCharacter() {
        const QString id = composer_->Character()->SelectedId(); if (id.isEmpty()) return;
        const QString placement = composer_->PlacementPicker()->currentData().toString();
        if (placement != QStringLiteral("camera_ground") && placement != QStringLiteral("camera_center") && placement != QStringLiteral("selected_anchor")) {
            report_->setPlainText(Text(L"请从生成位置列表选择人物位置。")); return;
        }
        QJsonArray equipment;
        for (const char* slot : {"head", "body", "leg", "gloves", "cape", "weapon0", "weapon1", "weapon2", "weapon3"}) {
            QString item = composer_->Equipment(slot)->SelectedId();
            if (item.isEmpty()) { report_->setPlainText(Text(L"请从装备列表选择装备，或选择保留原装备。")); return; }
            equipment.append(item == QStringLiteral("__keep__") ? QString() : item);
        }
        Submit("director_create_character", {{QStringLiteral("asset"), id}, {QStringLiteral("equipment"), equipment}, {QStringLiteral("placement"), placement}});
    }
    struct CatalogProgress { QString revision; QString state; QString message; int offset = 0; int total = 0; };
    QMap<QString, CatalogProgress> catalogs_;
    QString sceneName_, sceneRevision_, animationTarget_, lastSceneSelectedId_; QMap<QString, QString> characterSkeletons_; int catalogCursor_ = 0;
    void RefreshAnimationTarget() {
        const QString target = Target();
        if (animationTarget_ == target) return;
        animationTarget_ = target; catalogs_.remove(QStringLiteral("animation"));
        ResetKind(QStringLiteral("animation"));
    }
    void ResetCatalogs() {
        catalogs_.clear(); catalogCursor_ = 0; characterSkeletons_.clear();
        animationTarget_.clear();
        lastSceneSelectedId_.clear();
        wantedSelections_.clear(); animationAsset_->Reset(); composer_->ResetResources(); route_->ResetResources(); UpdateButtons();
    }
    void ResetKind(const QString& kind) {
        if (kind == QStringLiteral("animation")) { Remember(animationAsset_); animationAsset_->Reset(); route_->ResetAnimationsPreserveSteps(); }
        else if (kind == QStringLiteral("character")) { Remember(composer_->Character()); composer_->Character()->Reset(); characterSkeletons_.clear(); }
        else if (kind == QStringLiteral("path")) { Remember(route_->PathPicker()); route_->PathPicker()->Reset(); }
        else for (const char* slot : {"head", "body", "leg", "gloves", "cape", "weapon0", "weapon1", "weapon2", "weapon3"}) {
            if ((kind == QStringLiteral("weapon") && QByteArray(slot).startsWith("weapon")) || kind == QLatin1String(slot)) {
                auto* picker = composer_->Equipment(slot); Remember(picker); picker->Reset(); picker->Append(QStringLiteral("__keep__"), Text(L"人物原装备")); picker->Append(QStringLiteral("__none__"), Text(L"不装备")); picker->SelectId(QStringLiteral("__keep__")); Restore(picker);
            }
        }
    }
    QMap<QString, QString> wantedSelections_;
    QString playbackSummary_;
    void Remember(bar_resources::ResourcePicker* picker) {
        const QString id = picker->SelectedId(); if (!id.isEmpty()) wantedSelections_.insert(picker->objectName(), id);
    }
    void Restore(bar_resources::ResourcePicker* picker) {
        const auto found = wantedSelections_.constFind(picker->objectName());
        if (found != wantedSelections_.constEnd() && picker->SelectId(found.value())) wantedSelections_.remove(picker->objectName());
    }
    void AppendResource(const QString& kind, const QString& id, const QString& name, const QString& skeleton) {
        if (kind == QStringLiteral("animation")) { animationAsset_->Append(id, name); Restore(animationAsset_); route_->AppendAnimation(id, name); }
        else if (kind == QStringLiteral("character")) { composer_->Character()->Append(id, name); characterSkeletons_.insert(id, skeleton); Restore(composer_->Character()); }
        else if (kind == QStringLiteral("path")) { route_->PathPicker()->Append(id, name); Restore(route_->PathPicker()); }
        else for (const char* slot : {"head", "body", "leg", "gloves", "cape", "weapon0", "weapon1", "weapon2", "weapon3"})
            if ((kind == QStringLiteral("weapon") && QByteArray(slot).startsWith("weapon")) || kind == QLatin1String(slot)) { composer_->Equipment(slot)->Append(id, name); Restore(composer_->Equipment(slot)); }
    }
    void RefreshCatalogs() {
        static const QStringList kinds {QStringLiteral("animation"), QStringLiteral("character"), QStringLiteral("path"), QStringLiteral("head"), QStringLiteral("body"), QStringLiteral("leg"), QStringLiteral("gloves"), QStringLiteral("cape"), QStringLiteral("weapon")};
        int calls = 0;
        for (int inspected = 0; inspected < kinds.size() && calls < 3; ++inspected) {
            const QString kind = kinds[catalogCursor_++ % kinds.size()];
            CatalogProgress progress = catalogs_.value(kind);
            if ((progress.state == QStringLiteral("ready") && progress.offset >= progress.total) || progress.state == QStringLiteral("failed")) continue;
            QJsonObject response; ++calls;
            if (!Call({{QStringLiteral("action"), QStringLiteral("director_resources")}, {QStringLiteral("resource_kind"), kind}, {QStringLiteral("offset"), progress.offset}, {QStringLiteral("limit"), 128}, {QStringLiteral("target_id"), kind == QStringLiteral("animation") ? Target() : QString()}}, response)) return;
            if (String(response, "scene_revision", 32) != sceneRevision_) { ResetCatalogs(); return; }
            const QString revision = String(response, "resource_revision", 32), state = String(response, "resource_state", 16), message = String(response, "resource_message", 512);
            Need(revision.isEmpty() || Identifier(revision));
            Need(state == QStringLiteral("ready") || state == QStringLiteral("loading") || state == QStringLiteral("failed") || state == QStringLiteral("disconnected"));
            const int total = Integer(response, "resource_total"), offset = Integer(response, "resource_offset");
            Integer(response, "resource_scanned");
            const auto entriesValue = response.value(QStringLiteral("resources")); Need(entriesValue.isArray()); const auto entries = entriesValue.toArray(); Need(entries.size() <= 128);
            struct Entry { QString id; QString name; QString skeleton; }; QVector<Entry> parsed; QStringList ids;
            for (const auto& item : entries) {
                Need(item.isObject()); const auto resource = item.toObject(); Need(String(resource, "kind", 32) == kind);
                Entry entry {String(resource,"id",256),String(resource,"name",256),resource.value(QStringLiteral("skeleton")).isNull() ? QString() : String(resource,"skeleton",256)};
                Need(!entry.id.isEmpty() && !entry.name.isEmpty() && !ids.contains(entry.id)); ids.append(entry.id); parsed.append(entry);
                const auto category = resource.value(QStringLiteral("category")); Need(category.isNull() || category.isString());
            }
            Need(state != QStringLiteral("ready") || (offset == progress.offset && offset + entries.size() <= total));
            const bool changed = revision != progress.revision;
            if (changed) { ResetKind(kind); progress.offset = 0; }
            progress.revision = revision; progress.state = state; progress.total = total; progress.message = message;
            if (state == QStringLiteral("ready") && (!changed || offset == 0)) {
                Need(offset == progress.offset && (offset >= total || !parsed.isEmpty()));
                for (const auto& entry : parsed) AppendResource(kind, entry.id, entry.name, entry.skeleton);
                progress.offset += parsed.size();
            }
            catalogs_.insert(kind, progress);
        }
        const auto animations = catalogs_.value(QStringLiteral("animation")), people = catalogs_.value(QStringLiteral("character")), paths = catalogs_.value(QStringLiteral("path"));
        const QString detail = people.state == QStringLiteral("failed") ? people.message : animations.state == QStringLiteral("failed") ? animations.message : paths.state == QStringLiteral("failed") ? paths.message : people.state == QStringLiteral("loading") ? people.message : animations.state == QStringLiteral("loading") ? animations.message : paths.state == QStringLiteral("loading") ? paths.message : Text(L"目录自动分批读取；列表可直接选择，也可输入部分名称筛选。");
        resourceStatus_->setText(Text(L"动作：") + QString::number(animations.offset) + QLatin1Char('/') + QString::number(animations.total) + Text(L"    人物：") + QString::number(people.offset) + QLatin1Char('/') + QString::number(people.total) + Text(L"    路径：") + QString::number(paths.offset) + QLatin1Char('/') + QString::number(paths.total) + QStringLiteral("\n") + detail);
        UpdateButtons();
    }
    const std::uint64_t generation_;
    QTimer timer_;
    QLabel* connection_ = nullptr; QLabel* playback_ = nullptr;
    QLineEdit* modelAsset_ = nullptr; QLineEdit* soundAsset_ = nullptr;
    bar_resources::ResourcePicker* animationAsset_ = nullptr;
    bar_resources::CharacterComposerWidget* composer_ = nullptr;
    bar_resources::RoutePlannerWidget* route_ = nullptr;
    QLabel* resourceStatus_ = nullptr;
    QComboBox* objects_ = nullptr;
    QDoubleSpinBox* speed_ = nullptr; QDoubleSpinBox* dx_ = nullptr; QDoubleSpinBox* dy_ = nullptr;
    QDoubleSpinBox* dz_ = nullptr; QDoubleSpinBox* duration_ = nullptr;
    QCheckBox* loop_ = nullptr;
    QPushButton* addPrefab_ = nullptr; QPushButton* addMesh_ = nullptr; QPushButton* bindEntity_ = nullptr; QPushButton* clear_ = nullptr;
    QPushButton* playAnimation_ = nullptr; QPushButton* stopAnimation_ = nullptr;
    QPushButton* playSound_ = nullptr; QPushButton* stopSound_ = nullptr;
    QPushButton* playCamera_ = nullptr; QPushButton* stopCamera_ = nullptr;
    QPlainTextEdit* report_ = nullptr;
    bool connected_ = false;
    QString lastHistory_;
};

void DeleteOldDialog(std::uint64_t generation) {
    if (g_dialog && g_dialog->Generation() < generation) delete g_dialog.data();
}
} // namespace

int __cdecl BAR_PanelConfigure(BAR_PanelDataCallback callback) {
    try {
        if (!callback || BAR_MenuGetStatus() < 1 || BAR_MenuGetStatus() > 2) return 0;
        std::lock_guard<std::recursive_mutex> lock(g_dataMutex);
        g_data = callback; const auto generation = g_generation.fetch_add(1) + 1; g_configured.store(true);
        QCoreApplication* app = QCoreApplication::instance();
        if (!app || !QMetaObject::invokeMethod(app, [generation] { DeleteOldDialog(generation); }, Qt::QueuedConnection)) {
            g_data = nullptr; g_configured.store(false); return 0;
        }
        return 1;
    } catch (...) {
        std::lock_guard<std::recursive_mutex> lock(g_dataMutex);
        g_data = nullptr; g_configured.store(false); g_generation.fetch_add(1); return 0;
    }
}

int __cdecl BAR_PanelShow() {
    try {
        if (!g_configured.load() || BAR_MenuGetStatus() != 2) return 0;
        const auto generation = g_generation.load(); QCoreApplication* app = QCoreApplication::instance();
        if (!app || QCoreApplication::closingDown()) return 0;
        return QMetaObject::invokeMethod(app, [generation] {
            if (!g_configured.load() || g_generation.load() != generation) return;
            QMainWindow* owner = bar_menu::VerifiedMainWindow(); if (!owner) return;
            try {
                DeleteOldDialog(generation);
                if (g_dialog && g_dialog->parentWidget() != owner) delete g_dialog.data();
                if (!g_dialog) g_dialog = new DirectorDialog(owner, generation);
                const QPointer<DirectorDialog> alive(g_dialog);
                g_dialog->showNormal();
                if (!alive || !g_configured.load() || g_generation.load() != generation) return;
                alive->raise(); alive->activateWindow();
            } catch (...) { if (g_dialog && g_dialog->Generation() == generation) delete g_dialog.data(); }
        }, Qt::QueuedConnection) ? 1 : 0;
    } catch (...) { return 0; }
}

void __cdecl BAR_PanelShutdown() {
    try {
        std::uint64_t generation = 0;
        { std::lock_guard<std::recursive_mutex> lock(g_dataMutex);
          g_data = nullptr; g_configured.store(false); generation = g_generation.fetch_add(1) + 1; }
        QCoreApplication* app = QCoreApplication::instance();
        if (!app || QCoreApplication::closingDown()) return;
        QMetaObject::invokeMethod(app, [generation] { DeleteOldDialog(generation); }, Qt::QueuedConnection);
    } catch (...) { }
}
