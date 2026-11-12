// Offline Qt-only harness. Never loads TaleWorlds.Native.dll.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <QtCore/QCoreApplication>
#include <QtCore/QEvent>
#include <QtCore/QThread>
#include <QtCore/QPointer>
#include <QtWidgets/QAction>
#include <QtWidgets/QApplication>
#include <QtWidgets/QMainWindow>
#include <QtWidgets/QMenu>
#include <QtWidgets/QMenuBar>
#include <QtWidgets/QHBoxLayout>
#include <atomic>
#include <cstdio>
#include <mutex>
#include <string>
#include <thread>
#include <vector>
#include "../../Source/Native/RenderMenuBridge.h"
#include "../../Source/Native/MenuBarOwnership.h"

namespace {
int checks = 0;
std::atomic<int> opens{0};
std::atomic<DWORD> callbackThread{0};
std::mutex messagesMutex;
std::vector<std::wstring> messages;
void __cdecl Log(const wchar_t* message) {
    std::lock_guard<std::mutex> lock(messagesMutex);
    messages.emplace_back(message ? message : L"");
}
bool Logged(const wchar_t* needle) {
    std::lock_guard<std::mutex> lock(messagesMutex);
    for (const auto& message : messages)
        if (message.find(needle) != std::wstring::npos) return true;
    return false;
}
void ClearLogs() { std::lock_guard<std::mutex> lock(messagesMutex); messages.clear(); }
void __cdecl Open() { ++opens; callbackThread.store(GetCurrentThreadId()); }
void __cdecl OpenAndShutdown() { ++opens; BAR_MenuShutdown(); }
void Check(bool condition, const char* message) {
    ++checks;
    if (!condition) { std::fprintf(stderr, "FAILED: %s\n", message); std::exit(1); }
}
void Pump() {
    QCoreApplication::sendPostedEvents(nullptr, QEvent::MetaCall);
    QCoreApplication::processEvents();
}
QMenuBar* Setup(QMainWindow& window) {
    QMenuBar* bar = window.menuBar();
    bar->setObjectName(QStringLiteral("menuBar"));
    bar->addMenu(QStringLiteral("File"))->setObjectName(QStringLiteral("menuFile"));
    bar->addMenu(QString::fromWCharArray(L"帮助"))->setObjectName(QStringLiteral("menuHelp"));
    bar->addMenu(QStringLiteral("Other"))->setObjectName(QStringLiteral("menuOther"));
    return bar;
}
QAction* OurAction(QMenuBar* bar) {
    for (QAction* action : bar->actions())
        if (action->objectName() == QStringLiteral("BannerlordAnimationRender.OpenPanel")) return action;
    return nullptr;
}
void Stop() { BAR_MenuShutdown(); Pump(); Check(BAR_MenuGetStatus() == 0, "shutdown status"); }
}

int main(int argc, char** argv) {
    QApplication app(argc, argv);
    Check(GetModuleHandleW(L"TaleWorlds.Native.dll") == nullptr, "Native.dll absent");
    Check(BAR_MenuInitialize(0, Log, Open) == 0, "no host rejected");
    Check(BAR_MenuGetStatus() == -1, "host rejection status");
    Check(BAR_MenuInitialize(1, Log, Open) == 0, "bad host rejected without read fault");
    Check(BAR_MenuInitialize(0, nullptr, nullptr) == 0, "null callbacks rejected");
    Stop();
    QMainWindow window;
    QMenuBar* bar = Setup(window);
    std::thread initializer([&] {
        Check(bar_menu_testing::InitializeForWindow(&window, Log, Open) == 1,
            "worker initialize accepted");
    });
    initializer.join();
    Check(BAR_MenuGetStatus() == 1 && !OurAction(bar), "GUI installation is queued");
    Pump();
    Check(BAR_MenuGetStatus() == 2, "installed status");
    Check(Logged(L"stage=help_action"), "installed discovery logs actual menu stage");
    Check(Logged(L"menu_bar=1 direct_menu_bar=1 help_actions=1 reserved_actions=0"),
        "installed discovery reports exact object-name and parent counts");
    Check(Logged(L"test_fixture=1"), "offline fixture is explicitly distinct from native identity");
    const auto actions = bar->actions();
    Check(actions.size() == 4, "exactly one new action");
    Check(actions.at(1)->menu()->objectName() == QStringLiteral("menuHelp"), "translated Help located by name");
    Check(actions.at(2) == OurAction(bar), "inserted immediately after Help before trailing menu");
    Check(OurAction(bar)->text() == QString::fromWCharArray(L"动画编排"), "Chinese title");
    Check(OurAction(bar)->menu() == nullptr, "direct panel action");
    OurAction(bar)->trigger();
    Check(opens.load() == 1 && callbackThread.load() == GetCurrentThreadId(), "callback on GUI thread");
    Check(bar_menu_testing::InitializeForWindow(&window, Log, Open) == 1, "repeat initialize accepted");
    Pump();
    Check(bar->actions().size() == 4, "repeat initialize deduplicated");
    QAction* previous = OurAction(bar);
    std::thread shutdown([] { BAR_MenuShutdown(); });
    shutdown.join();
    previous->trigger();
    Check(opens.load() == 1, "callback cleared before queued GUI removal");
    Pump();
    Check(bar->actions().size() == 3 && !OurAction(bar), "shutdown removes only owned action");
    Check(bar_menu_testing::InitializeForWindow(&window, Log, Open) == 1, "reinitialize accepted");
    BAR_MenuShutdown();
    Pump();
    Check(!OurAction(bar) && BAR_MenuGetStatus() == 0, "generation cancels pending install");
    Check(bar_menu_testing::InitializeForWindow(&window, Log, Open) == 1, "first generation queued");
    BAR_MenuShutdown();
    Check(bar_menu_testing::InitializeForWindow(&window, Log, Open) == 1, "replacement generation queued");
    Pump();
    Check(OurAction(bar) && bar->actions().size() == 4, "old shutdown cannot delete new generation");
    Stop();
    Check(bar_menu_testing::InitializeForWindow(&window, Log, OpenAndShutdown) == 1,
        "reentrant shutdown callback queued");
    Pump();
    OurAction(bar)->trigger();
    Check(BAR_MenuGetStatus() == 0, "callback may shut down without deadlock");
    Pump();
    Check(!OurAction(bar), "reentrant shutdown removes action");
    {
        QMainWindow wrapped;
        QMenuBar* wrappedBar = Setup(wrapped);
        const QPointer<QMenuBar> preserved(wrappedBar);
        auto* menuContainer = new QWidget(&wrapped);
        auto* menuLayout = new QHBoxLayout(menuContainer);
        menuLayout->addWidget(wrappedBar);
        wrapped.setMenuBar(nullptr);
        wrapped.setMenuWidget(menuContainer);
        Check(preserved && wrappedBar->parentWidget() == menuContainer,
            "exact editor layout reparents existing menubar to its internal container");
        Check(wrapped.menuWidget() == menuContainer && bar_menu_policy::OwnsMenuBar(&wrapped, wrappedBar),
            "production ownership accepts the editor's active wrapped menuWidget");
        ClearLogs();
        Check(bar_menu_testing::InitializeForWindow(&wrapped, Log, Open) == 1, "wrapped editor menu installation queued");
        Pump();
        Check(preserved && BAR_MenuGetStatus() == 2 && OurAction(wrappedBar), "wrapped editor menu installs without replacing original bar");
        Check(Logged(L"direct_menu_bar=0") && Logged(L"owned_menu_bar=1"), "wrapped ownership and direct-parent difference are logged");
        Check(bar_menu::VerifiedMainWindow() == &wrapped, "wrapped menu remains valid panel owner");
        const auto wrappedActions = wrappedBar->actions();
        Check(wrappedActions.at(2) == OurAction(wrappedBar), "wrapped menu entry is immediately after Help");
        const int oldOpens = opens.load();
        OurAction(wrappedBar)->trigger();
        Check(opens.load() == oldOpens + 1, "wrapped menu action opens panel exactly once");
        Stop();
        Check(preserved && !OurAction(wrappedBar) && wrappedBar->actions().size() == 3,
            "wrapped shutdown removes only mod action and preserves host menu");
        Check(wrapped.menuWidget() == menuContainer, "getter-only discovery preserves native menuWidget wrapper");
    }
    auto* collision = bar->addAction(QStringLiteral("foreign"));
    collision->setObjectName(QStringLiteral("BannerlordAnimationRender.OpenPanel"));
    Check(bar_menu_testing::InitializeForWindow(&window, Log, Open) == 1, "collision request queued");
    Pump();
    Check(BAR_MenuGetStatus() == -4 && bar->actions().size() == 4, "collision refuses mutation");
    Stop();
    bar->removeAction(collision); delete collision;
    QMainWindow missing;
    missing.menuBar()->setObjectName(QStringLiteral("menuBar"));
    missing.menuBar()->addMenu(QStringLiteral("Help")); // no verified objectName
    bar_menu_testing::SetRetryLimit(1);
    ClearLogs();
    Check(bar_menu_testing::InitializeForWindow(&missing, Log, Open) == 1, "missing Help request queued");
    Pump();
    Check(BAR_MenuGetStatus() == -3 && missing.menuBar()->actions().size() == 1,
        "unverified Help title rejected with finite retry");
    Check(Logged(L"stage=help_action") && Logged(L"help_actions=0"),
        "missing Help logs the failing stage and count");
    Check(Logged(L"see preceding stage/count diagnostic"), "timeout points at structured diagnostics");
    Stop();
    QMainWindow misnamed;
    misnamed.menuBar()->setObjectName(QStringLiteral("MenuBar"));
    misnamed.menuBar()->addMenu(QStringLiteral("Help"))->setObjectName(QStringLiteral("menuHelp"));
    ClearLogs();
    Check(bar_menu_testing::InitializeForWindow(&misnamed, Log, Open) == 1, "misnamed bar queued");
    Pump();
    Check(BAR_MenuGetStatus() == -3 && misnamed.menuBar()->actions().size() == 1,
        "menuBar case mismatch still rejected without mutation");
    Check(Logged(L"stage=menu_bar") && Logged(L"menu_bar=0 direct_menu_bar=0"),
        "missing menuBar logs separate failing stage");
    Stop();
    ClearLogs();
    Check(bar_menu_testing::InitializeForWindow(nullptr, Log, Open) == 1, "empty-owner discovery queued");
    Pump();
    Check(BAR_MenuGetStatus() == -3, "empty-owner discovery finite timeout");
    Check(Logged(L"stage=main_window") && Logged(L"owner_read=0 owner_present=0") &&
        Logged(L"test_fixture=0"), "discovery logs failed native owner and main-window stage");
    Stop();
    auto* transient = new QMainWindow;
    Setup(*transient);
    Check(bar_menu_testing::InitializeForWindow(transient, Log, Open) == 1, "transient window queued");
    Pump(); Check(BAR_MenuGetStatus() == 2, "transient installed");
    delete transient;
    Check(BAR_MenuGetStatus() == 1, "destroyed window returns to waiting without dangling widgets");
    Stop();
    Check(GetModuleHandleW(L"TaleWorlds.Native.dll") == nullptr, "Native.dll never loaded");
    std::printf("MenuBridgeTests: %d checks passed (Qt %s, offscreen).\n", checks, qVersion());
    return 0;
}
