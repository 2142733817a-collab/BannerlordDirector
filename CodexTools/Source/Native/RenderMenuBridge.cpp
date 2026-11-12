#include "RenderMenuBridge.h"
#include "MenuBarOwnership.h"
#include "ReplayPatchPolicy.h"

#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <bcrypt.h>
#include <QtCore/QCoreApplication>
#include <QtCore/QMetaObject>
#include <QtCore/QPointer>
#include <QtCore/QThread>
#include <QtCore/QTimer>
#include <QtWidgets/QAction>
#include <QtWidgets/QApplication>
#include <QtWidgets/QMainWindow>
#include <QtWidgets/QMenu>
#include <QtWidgets/QMenuBar>
#include <array>
#include <atomic>
#include <cstring>
#include <mutex>
#include <string>

namespace {
constexpr std::uintptr_t BaseWindowVtableRva = 0x13C6F20;
constexpr wchar_t ActionName[] = L"BannerlordAnimationRender.OpenPanel";
constexpr int RetryIntervalMs = 500;
constexpr int RetryAttempts = 120;
std::atomic<int> g_status{0};
std::atomic<std::uint64_t> g_generation{0};
std::recursive_mutex g_callbacksMutex;
BAR_MenuLogCallback g_log = nullptr;
BAR_MenuOpenPanelCallback g_openPanel = nullptr;
std::uintptr_t g_nativeBase = 0;
int g_retryLimit = RetryAttempts;

void Log(const wchar_t* message) noexcept {
    std::lock_guard<std::recursive_mutex> lock(g_callbacksMutex);
    if (g_log) {
        try { g_log(message); } catch (...) { /* callbacks must not unwind into Qt */ }
    }
}

void OpenPanel() noexcept {
    std::lock_guard<std::recursive_mutex> lock(g_callbacksMutex);
    if (g_openPanel) {
        try { g_openPanel(); } catch (...) { Log(L"menu callback failed"); }
    }
}

bool Read(std::uintptr_t address, void* destination, std::size_t size) noexcept {
    SIZE_T copied = 0;
    return address && ReadProcessMemory(GetCurrentProcess(),
        reinterpret_cast<const void*>(address), destination, size, &copied) && copied == size;
}

bool ReadMainWindowOwner(std::uintptr_t base, std::uintptr_t& owner) noexcept {
    owner = 0;
    std::uintptr_t application = 0;
    return base && base <= (std::numeric_limits<std::uintptr_t>::max)() -
        bar_menu_policy::NativeApplicationGlobalRva &&
        Read(base + bar_menu_policy::NativeApplicationGlobalRva,
            &application, sizeof(application)) && application &&
        application <= (std::numeric_limits<std::uintptr_t>::max)() -
            bar_menu_policy::MainWindowOwnerOffset &&
        Read(application + bar_menu_policy::MainWindowOwnerOffset, &owner, sizeof(owner));
}

template<std::size_t N>
bool BytesEqual(std::uintptr_t address, const std::array<unsigned char, N>& expected) {
    std::array<unsigned char, N> actual{};
    return Read(address, actual.data(), actual.size()) && actual == expected;
}

bool FileDigestMatches(const wchar_t* path) {
    HANDLE file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE |
        FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, nullptr);
    if (file == INVALID_HANDLE_VALUE) return false;
    LARGE_INTEGER size{};
    bool okay = GetFileSizeEx(file, &size) &&
        size.QuadPart == static_cast<LONGLONG>(bar::NativeFileSize);
    BCRYPT_ALG_HANDLE algorithm = nullptr;
    BCRYPT_HASH_HANDLE hash = nullptr;
    std::array<unsigned char, 32> digest{};
    if (okay) okay = BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA256_ALGORITHM,
        nullptr, 0) >= 0;
    if (okay) okay = BCryptCreateHash(algorithm, &hash, nullptr, 0, nullptr, 0, 0) >= 0;
    std::array<unsigned char, 65536> buffer{};
    while (okay) {
        DWORD count = 0;
        if (!ReadFile(file, buffer.data(), static_cast<DWORD>(buffer.size()), &count, nullptr)) {
            okay = false;
            break;
        }
        if (!count) break;
        okay = BCryptHashData(hash, buffer.data(), count, 0) >= 0;
    }
    if (okay) okay = BCryptFinishHash(hash, digest.data(), static_cast<ULONG>(digest.size()), 0) >= 0;
    if (hash) BCryptDestroyHash(hash);
    if (algorithm) BCryptCloseAlgorithmProvider(algorithm, 0);
    CloseHandle(file);
    if (!okay) return false;
    constexpr char digits[] = "0123456789abcdef";
    char hex[65]{};
    for (std::size_t i = 0; i != digest.size(); ++i) {
        hex[i * 2] = digits[digest[i] >> 4];
        hex[i * 2 + 1] = digits[digest[i] & 15];
    }
    return std::strcmp(hex, bar::NativeSha256) == 0;
}

bool SupportedHost(std::uintptr_t base) {
    if (!base || reinterpret_cast<std::uintptr_t>(GetModuleHandleW(L"TaleWorlds.Native.dll")) != base)
        return false;
    IMAGE_DOS_HEADER dos{};
    IMAGE_NT_HEADERS64 nt{};
    if (!Read(base, &dos, sizeof(dos)) || dos.e_magic != IMAGE_DOS_SIGNATURE ||
        dos.e_lfanew <= 0 || dos.e_lfanew > 0x100000 ||
        !Read(base + static_cast<std::uintptr_t>(dos.e_lfanew), &nt, sizeof(nt)) ||
        nt.Signature != IMAGE_NT_SIGNATURE || nt.FileHeader.Machine != IMAGE_FILE_MACHINE_AMD64 ||
        nt.OptionalHeader.Magic != IMAGE_NT_OPTIONAL_HDR64_MAGIC ||
        nt.FileHeader.TimeDateStamp != bar::NativeTimestamp ||
        nt.OptionalHeader.SizeOfImage != bar::NativeImageSize) return false;
    // The base constructor installs QEditWindow; the derived constructor then
    // replaces it with the live EditWindow primary vtable.
    constexpr std::array<unsigned char, 10> constructorBytes{
        0x48,0x8D,0x05,0xA7,0xCE,0xEB,0x00,0x48,0x89,0x07};
    constexpr std::array<unsigned char, 10> derivedConstructorBytes{
        0x48,0x8D,0x05,0x12,0x18,0xF1,0x00,0x49,0x89,0x07};
    // qt_interface.cpp loads the application and publishes the constructed
    // EditWindow into application+0xA0. No native function is executed here.
    constexpr std::array<unsigned char, 7> applicationGlobalBytes{
        0x48,0x8B,0x35,0x5B,0xEB,0x82,0x01};
    constexpr std::array<unsigned char, 13> ownerAssignmentBytes{
        0xE8,0x71,0x7B,0x3F,0x00,0x90,0x48,0x89,0x86,0xA0,0x00,0x00,0x00};
    constexpr std::array<unsigned char, 26> metaObjectBytes{
        0x48,0x8B,0x49,0x08,0x48,0x83,0x79,0x28,0x00,0x74,0x07,0x48,
        0xFF,0x25,0x96,0x84,0x99,0x00,0x48,0x8D,0x05,0x07,0x5F,0xF3,0x00,0xC3};
    // retranslateUi reads Ui+300 and translates the Help menu. Translation hooks
    // may alter its displayed title; the menu's objectName is invariant.
    constexpr std::array<unsigned char, 25> helpBytes{
        0x48,0x8B,0x9F,0x00,0x03,0x00,0x00,0xC7,0x44,0x24,0x20,0xFF,0xFF,
        0xFF,0xFF,0x45,0x33,0xC9,0x4C,0x8D,0x05,0xB3,0xCB,0xEB,0x00};
    if (!BytesEqual(base + 0x50A072, constructorBytes) ||
        !BytesEqual(base + 0x4A8287, derivedConstructorBytes) ||
        !BytesEqual(base + 0xB0476, applicationGlobalBytes) ||
        !BytesEqual(base + 0xB06AA, ownerAssignmentBytes) ||
        !BytesEqual(base + 0x8F8F00, metaObjectBytes) ||
        !BytesEqual(base + 0x509AC4, helpBytes)) return false;
    std::array<wchar_t, 32768> path{};
    DWORD length = GetModuleFileNameW(reinterpret_cast<HMODULE>(base), path.data(),
        static_cast<DWORD>(path.size()));
    if (!length || length >= path.size() || !FileDigestMatches(path.data())) return false;
    std::wstring directory(path.data());
    const auto slash = directory.find_last_of(L"\\/");
    if (slash == std::wstring::npos) return false;
    directory.resize(slash + 1);
    for (const wchar_t* name : {L"Qt5Core.dll", L"Qt5Gui.dll", L"Qt5Widgets.dll"}) {
        HMODULE module = GetModuleHandleW(name);
        if (!module) return false;
        length = GetModuleFileNameW(module, path.data(), static_cast<DWORD>(path.size()));
        const std::wstring expected = directory + name;
        if (!length || length >= path.size() || _wcsicmp(path.data(), expected.c_str())) return false;
    }
    return std::strcmp(qVersion(), "5.11.2") == 0;
}

class MenuContext;
QPointer<MenuContext> g_context; // Access exclusively on Qt's GUI thread.

struct Identification {
    int topLevel = 0;
    int readableVtable = 0;
    int baseVtable = 0;
    int exactVtable = 0;
    int qtClass = 0;
    int ownerMatches = 0;
    int identities = 0;
    int menuBars = 0;
    int directMenuBars = 0;
    int ownedMenuBars = 0;
    int helpActions = 0;
    int reservedActions = 0;
    bool ownerRead = false;
    bool ownerPresent = false;
    bool testFixture = false;
    const char* stage = "main_window";

    std::wstring Message() const {
        // No titles, user paths or pointer addresses are logged by discovery.
        const QString text = QStringLiteral("menu identification: stage=%1 top_level=%2 "
            "readable_vtable=%3 base_vtable=%4 exact_vtable=%5 qt_class=%6 "
            "owner_read=%7 owner_present=%8 owner_matches=%9 identities=%10 "
            "menu_bar=%11 direct_menu_bar=%12 help_actions=%13 reserved_actions=%14 "
            "test_fixture=%15 owned_menu_bar=%16")
            .arg(QString::fromLatin1(stage)).arg(topLevel).arg(readableVtable)
            .arg(baseVtable).arg(exactVtable).arg(qtClass).arg(ownerRead ? 1 : 0)
            .arg(ownerPresent ? 1 : 0).arg(ownerMatches).arg(identities)
            .arg(menuBars).arg(directMenuBars).arg(helpActions).arg(reservedActions)
            .arg(testFixture ? 1 : 0).arg(ownedMenuBars);
        return text.toStdWString();
    }
};

class MenuContext final : public QObject {
public:
    MenuContext(QCoreApplication* app, std::uint64_t generation, std::uintptr_t base,
        QMainWindow* testWindow = nullptr)
        : QObject(app), generation_(generation), base_(base), testWindow_(testWindow) {
        timer_.setParent(this);
        timer_.setInterval(RetryIntervalMs);
        QObject::connect(&timer_, &QTimer::timeout, this, [this] { SafeTryInstall(); });
    }

    ~MenuContext() override {
        RemoveAction();
        if (Current() && g_status.load() > 0) g_status.store(0);
    }
    std::uint64_t Generation() const { return generation_; }
    void Start() { timer_.start(); SafeTryInstall(); }
    QMainWindow* VerifiedWindow() const {
        if (!Current() || g_status.load() != 2 || !window_ || !action_ || !bar_ ||
            !bar_menu_policy::OwnsMenuBar(window_.data(), bar_.data())) return nullptr;
#ifdef BAR_MENU_TESTING
        if (testWindow_ && testWindow_ == window_) return window_.data();
#endif
        std::uintptr_t vtable = 0, nativeOwner = 0;
        return ReadMainWindowOwner(base_, nativeOwner) &&
            Read(reinterpret_cast<std::uintptr_t>(window_.data()), &vtable, sizeof(vtable)) &&
            vtable == base_ + bar_menu_policy::MainWindowVtableRva &&
            bar_menu_policy::IsMainWindowIdentity(base_,
                reinterpret_cast<std::uintptr_t>(window_.data()), vtable, nativeOwner,
                window_->metaObject()->className())
            ? window_.data() : nullptr;
    }

private:
    bool Current() const {
        return g_generation.load(std::memory_order_acquire) == generation_;
    }
    QMainWindow* FindMainWindow(Identification& diagnostic) const {
        const auto widgets = QApplication::topLevelWidgets();
        diagnostic.topLevel = widgets.size();
#ifdef BAR_MENU_TESTING
        if (testWindow_) {
            diagnostic.testFixture = true;
            diagnostic.identities = 1;
            return testWindow_.data();
        }
#endif
        std::uintptr_t nativeOwner = 0;
        diagnostic.ownerRead = ReadMainWindowOwner(base_, nativeOwner);
        diagnostic.ownerPresent = diagnostic.ownerRead && nativeOwner;
        QMainWindow* found = nullptr;
        for (QWidget* widget : widgets) {
            std::uintptr_t vtable = 0;
            if (!Read(reinterpret_cast<std::uintptr_t>(widget), &vtable, sizeof(vtable))) continue;
            ++diagnostic.readableVtable;
            if (vtable == base_ + BaseWindowVtableRva) ++diagnostic.baseVtable;
            if (vtable != base_ + bar_menu_policy::MainWindowVtableRva) continue;
            ++diagnostic.exactVtable;
            const char* metaClass = widget->metaObject()->className();
            if (metaClass && std::strcmp(metaClass, "QEditWindow") == 0) ++diagnostic.qtClass;
            if (nativeOwner == reinterpret_cast<std::uintptr_t>(widget)) ++diagnostic.ownerMatches;
            if (bar_menu_policy::IsMainWindowIdentity(base_, reinterpret_cast<std::uintptr_t>(widget),
                vtable, nativeOwner, metaClass)) {
                ++diagnostic.identities;
                found = static_cast<QMainWindow*>(widget);
            }
        }
        // The exact derived native type must be unique even if only one of two
        // candidates is currently published by the native application.
        return diagnostic.exactVtable == 1 && diagnostic.identities == 1 ? found : nullptr;
    }
    void RemoveAction() {
        if (action_) {
            QObject::disconnect(action_, nullptr, this, nullptr);
            if (bar_) bar_->removeAction(action_);
            delete action_.data();
        }
        action_.clear();
        bar_.clear();
        window_.clear();
    }
    void Fail(int code, const wchar_t* message) {
        timer_.stop();
        if (Current()) { g_status.store(code); Log(message); }
    }
    void LogIdentification(const Identification& diagnostic, bool force = false) {
        const auto message = diagnostic.Message();
        if (!force && lastIdentification_ == message) return;
        lastIdentification_ = message;
        Log(message.c_str());
    }
    void Wait(const Identification& diagnostic) {
        const bool expired = ++attempts_ >= g_retryLimit;
        const QPointer<MenuContext> alive(this);
        LogIdentification(diagnostic, expired);
        if (!alive || !Current()) return;
        if (expired)
            Fail(-3, L"menu identification timed out; see preceding stage/count diagnostic");
    }
    void SafeTryInstall() noexcept {
        const QPointer<MenuContext> alive(this);
        try { TryInstall(); }
        catch (...) {
            if (alive && Current()) {
                RemoveAction(); Fail(-4, L"menu installation failed with a C++ exception");
            }
        }
    }
    void TryInstall() {
        if (!Current()) { timer_.stop(); return; }
        Identification diagnostic;
        QMainWindow* window = FindMainWindow(diagnostic);
        if (!window) { Wait(diagnostic); return; }
        // findChildren uses Qt's official meta-object API and works with localized titles.
        const auto bars = window->findChildren<QMenuBar*>(QStringLiteral("menuBar"));
        diagnostic.stage = "menu_bar";
        diagnostic.menuBars = bars.size();
        for (QMenuBar* candidate : bars) {
            if (candidate->parentWidget() == window) ++diagnostic.directMenuBars;
            if (bar_menu_policy::OwnsMenuBar(window, candidate)) ++diagnostic.ownedMenuBars;
        }
        if (diagnostic.menuBars != 1 || diagnostic.ownedMenuBars != 1) {
            Wait(diagnostic); return;
        }
        QMenuBar* bar = bars.front();
        QAction* help = nullptr;
        const auto actions = bar->actions();
        for (QAction* item : actions) {
            if (item->menu() && item->menu()->objectName() == QStringLiteral("menuHelp")) {
                ++diagnostic.helpActions;
                help = item;
            }
            if (item->objectName() == QString::fromWCharArray(ActionName)) ++diagnostic.reservedActions;
        }
        diagnostic.stage = "help_action";
        if (!help) { Wait(diagnostic); return; }
        const QPointer<MenuContext> alive(this);
        const QPointer<QMainWindow> candidateWindow(window);
        const QPointer<QMenuBar> candidateBar(bar);
        LogIdentification(diagnostic);
        if (!alive || !Current() || !candidateWindow || !candidateBar) return;
        if (diagnostic.helpActions != 1) {
            Fail(-4, L"menu install refused: duplicate menuHelp"); return;
        }
        if (diagnostic.reservedActions != 0) {
            Fail(-4, L"menu install refused: reserved action name already exists"); return;
        }
        const int helpIndex = actions.indexOf(help);
        QAction* before = helpIndex + 1 < actions.size() ? actions.at(helpIndex + 1) : nullptr;
        auto* action = new QAction(QString::fromWCharArray(L"动画编排"), bar);
        action->setObjectName(QString::fromWCharArray(ActionName));
        action->setMenuRole(QAction::NoRole);
        QObject::connect(action, &QAction::triggered, this, [this] {
            if (Current()) OpenPanel();
        });
        bar_ = bar;
        action_ = action;
        window_ = window;
        bar->insertAction(before, action);
        const auto installed = bar->actions();
        if (installed.indexOf(action) != installed.indexOf(help) + 1) {
            RemoveAction(); Fail(-4, L"menu insertion order verification failed"); return;
        }
        QObject::connect(window, &QObject::destroyed, this, [this] {
            action_.clear(); bar_.clear(); window_.clear();
            if (Current()) {
                g_status.store(1); attempts_ = 0; lastIdentification_.clear(); timer_.start();
                Log(L"editor window destroyed; waiting for replacement menu");
            }
        });
        timer_.stop();
        g_status.store(2);
        Log(L"animation render menu installed immediately after menuHelp on Qt GUI thread");
    }

    const std::uint64_t generation_;
    const std::uintptr_t base_;
    QPointer<QMainWindow> testWindow_;
    QPointer<QMainWindow> window_;
    QTimer timer_;
    QPointer<QMenuBar> bar_;
    QPointer<QAction> action_;
    int attempts_ = 0;
    std::wstring lastIdentification_;
};

int QueueInitialize(std::uintptr_t base, BAR_MenuLogCallback log, BAR_MenuOpenPanelCallback open,
    QMainWindow* testWindow = nullptr) {
    std::lock_guard<std::recursive_mutex> lifecycle(g_callbacksMutex);
    QCoreApplication* app = QCoreApplication::instance();
    if (!app || !open || !log || QCoreApplication::closingDown() ||
        !app->inherits("QApplication")) return 0;
    if (g_status.load() > 0) {
        if (g_nativeBase != base) return 0;
        std::lock_guard<std::recursive_mutex> callbacks(g_callbacksMutex);
        g_log = log; g_openPanel = open;
        return 1;
    }
    { std::lock_guard<std::recursive_mutex> callbacks(g_callbacksMutex);
      g_log = log; g_openPanel = open; }
    g_nativeBase = base;
    const auto generation = g_generation.fetch_add(1) + 1;
    g_status.store(1);
    const bool queued = QMetaObject::invokeMethod(app, [app, generation, base, testWindow] {
        if (g_generation.load() != generation) return;
        if (g_context) delete g_context.data();
        try {
            g_context = new MenuContext(app, generation, base, testWindow);
            g_context->Start();
        } catch (...) {
            g_status.store(-4); Log(L"menu installation allocation failed");
        }
    }, Qt::QueuedConnection);
    if (!queued) { g_status.store(-2); Log(L"menu GUI dispatch failed"); return 0; }
    Log(L"menu installation queued; maximum initial wait 60 seconds");
    return 1;
}
} // namespace

QMainWindow* bar_menu::VerifiedMainWindow() {
    QCoreApplication* app = QCoreApplication::instance();
    if (!app || QThread::currentThread() != app->thread() || !g_context) return nullptr;
    return g_context->VerifiedWindow();
}

int __cdecl BAR_MenuInitialize(std::uintptr_t base, BAR_MenuLogCallback log,
    BAR_MenuOpenPanelCallback open) {
    try {
        if (!log || !open || !SupportedHost(base)) {
            // Do not replace active callbacks/status on an invalid repeated request.
            if (g_status.load() <= 0) g_status.store(-1);
            if (log) log(L"menu bridge inactive: unsupported editor/Qt fingerprint or missing callback");
            return 0;
        }
        HMODULE pinned = nullptr;
        if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS |
            GET_MODULE_HANDLE_EX_FLAG_PIN, reinterpret_cast<LPCWSTR>(&BAR_MenuInitialize),
            &pinned)) return 0;
        const int result = QueueInitialize(base, log, open);
        if (!result && g_status.load() <= 0) g_status.store(-2);
        return result;
    } catch (...) { if (g_status.load() <= 0) g_status.store(-1); return 0; }
}

int __cdecl BAR_MenuGetStatus() { return g_status.load(std::memory_order_acquire); }

void __cdecl BAR_MenuShutdown() {
    try {
    std::lock_guard<std::recursive_mutex> lifecycle(g_callbacksMutex);
    { std::lock_guard<std::recursive_mutex> callbacks(g_callbacksMutex);
      g_openPanel = nullptr; g_log = nullptr; }
    const auto previous = g_generation.fetch_add(1);
    g_status.store(0);
    QCoreApplication* app = QCoreApplication::instance();
    if (!app || QCoreApplication::closingDown()) return;
    QMetaObject::invokeMethod(app, [previous] {
        if (g_context && g_context->Generation() <= previous) delete g_context.data();
    }, Qt::QueuedConnection);
    } catch (...) { g_status.store(0); }
}

#ifdef BAR_MENU_TESTING
namespace bar_menu_testing {
int InitializeForWindow(QMainWindow* window, BAR_MenuLogCallback log,
    BAR_MenuOpenPanelCallback open) { return QueueInitialize(0, log, open, window); }
void SetRetryLimit(int attempts) { g_retryLimit = attempts > 0 ? attempts : RetryAttempts; }
}
#endif
