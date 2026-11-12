#pragma once
#include <QtWidgets/QMainWindow>
#include <QtWidgets/QMenuBar>

namespace bar_menu_policy {
// The editor may wrap its menubar in an internal widget. Accept the verified
// window's descendant menubar, but never borrow a floating or nested editor's.
inline bool OwnsMenuBar(const QMainWindow* window, const QMenuBar* bar) {
    if (!window || !bar || bar->window() != window) return false;
    const QWidget* menuRoot = window->menuWidget(); // Getter only; never creates/replaces a menubar.
    if (!menuRoot || menuRoot->parentWidget() != window) return false;
    bool inMenuWidget = false;
    const QWidget* parent = bar;
    for (int depth = 0; parent && depth < 64; ++depth, parent = parent->parentWidget()) {
        if (parent == window) return inMenuWidget;
        if (parent == menuRoot) inMenuWidget = true;
        if (qobject_cast<const QMainWindow*>(parent)) return false;
    }
    return false;
}
}
