// Pure production-policy regression. No Qt app, game DLL, window or process reads.
#include "../../Source/Native/RenderMenuBridge.h"
#include <cstdio>
#include <cstdlib>
#include <limits>

namespace {
int checks = 0;
void Check(bool passed, const char* description) {
    ++checks;
    std::printf("%s: %s\n", passed ? "PASS" : "FAIL", description);
    if (!passed) std::exit(1);
}
}

int main() {
#ifdef BAR_MENU_TESTING
#error Identity regression must not enable the injected-window bypass.
#endif
    using bar_menu_policy::IsMainWindowIdentity;
    using bar_menu_policy::MainWindowVtableRva;
    constexpr std::uintptr_t nativeBase = 0x180000000;
    constexpr std::uintptr_t widget = 0x123400000;
    constexpr std::uintptr_t derivedVtable = nativeBase + 0x13B9AA0;
    constexpr std::uintptr_t oldBaseVtable = nativeBase + 0x13C6F20;
    constexpr const char* qtClass = "QEditWindow";

    // Fixed from the exact supported on-disk Native constructor and RTTI, not
    // computed from the policy constant: the old base-vtable predicate fails.
    Check(MainWindowVtableRva == 0x13B9AA0,
        "policy uses constructed EditWindow primary vtable, not base QEditWindow");
    Check(IsMainWindowIdentity(nativeBase, widget, derivedVtable, widget, qtClass),
        "actual derived vtable with inherited Qt QEditWindow metadata is accepted");
    Check(!IsMainWindowIdentity(nativeBase, widget, oldBaseVtable, widget, qtClass),
        "base constructor vtable is rejected after derived construction");
    Check(!IsMainWindowIdentity(nativeBase, widget, derivedVtable, widget + 8, qtClass),
        "exact class and vtable cannot override wrong native application owner");
    Check(!IsMainWindowIdentity(nativeBase, widget, derivedVtable, 0, qtClass),
        "missing native application owner is rejected");
    Check(!IsMainWindowIdentity(0, widget, derivedVtable, widget, qtClass),
        "missing supported Native base is rejected");
    Check(!IsMainWindowIdentity(nativeBase, 0, derivedVtable, 0, qtClass),
        "null candidate cannot pass by matching null owner");
    Check(!IsMainWindowIdentity(nativeBase, widget, 0, widget, qtClass),
        "unreadable or null candidate vtable is rejected");
    Check(!IsMainWindowIdentity(nativeBase, widget, derivedVtable + 8, widget, qtClass),
        "nearby or secondary vtable is rejected");
    Check(!IsMainWindowIdentity(nativeBase + 0x10000, widget, derivedVtable, widget, qtClass),
        "same RVA in a different native image base is rejected");
    Check(!IsMainWindowIdentity(nativeBase, widget, derivedVtable, widget, nullptr),
        "null Qt metadata is rejected");
    Check(!IsMainWindowIdentity(nativeBase, widget, derivedVtable, widget, ""),
        "empty Qt metadata is rejected");
    Check(!IsMainWindowIdentity(nativeBase, widget, derivedVtable, widget, "QMainWindow"),
        "generic QMainWindow metadata is rejected even with forged exact vtable");
    Check(!IsMainWindowIdentity(nativeBase, widget, derivedVtable, widget, "EditWindow"),
        "C++ RTTI name is not substituted for inherited Qt className");
    Check(!IsMainWindowIdentity(nativeBase, widget, derivedVtable, widget, "QDialog"),
        "unrelated Qt widget metadata is rejected");
    Check(!IsMainWindowIdentity(nativeBase, widget, derivedVtable, widget, "qEditWindow"),
        "class matching is case sensitive");
    Check(!IsMainWindowIdentity(nativeBase, widget, derivedVtable, widget, "QEditWindowSuffix"),
        "class name prefix lookalike is rejected");
    Check(!IsMainWindowIdentity(nativeBase, widget, derivedVtable, widget, " QEditWindow"),
        "leading whitespace lookalike is rejected");
    Check(!IsMainWindowIdentity(nativeBase, widget, derivedVtable, widget, "QEditWindow "),
        "trailing whitespace lookalike is rejected");

    constexpr std::uintptr_t relocatedBase = 0x7FFA11000000;
    Check(IsMainWindowIdentity(relocatedBase, widget,
        relocatedBase + 0x13B9AA0, widget, qtClass),
        "ASLR relocation preserves exact identity relative to supported Native base");
    constexpr std::uintptr_t maximum = (std::numeric_limits<std::uintptr_t>::max)();
    constexpr std::uintptr_t overflowBase = maximum - 0x13B9AA0 + 1;
    Check(!IsMainWindowIdentity(overflowBase, widget,
        0, widget, qtClass),
        "nativeBase plus vtable RVA overflow cannot match a wrapped pointer");
    Check(IsMainWindowIdentity(maximum - 0x13B9AA0, widget, maximum, widget, qtClass),
        "nonoverflowing address boundary is handled deterministically");

    std::printf("MenuIdentityRegression: %d checks passed (pure policy; no Qt/game/UI).\n", checks);
    return 0;
}
