#include "../../Source/Native/MenuBarOwnership.h"
#include <QtCore/QPointer>
#include <QtWidgets/QApplication>
#include <QtWidgets/QHBoxLayout>
#include <QtWidgets/QWidget>
#include <iostream>

namespace {
int passed = 0;
int failed = 0;
void Check(bool condition, const char* label) {
    if (condition) { ++passed; std::cout << "PASS: " << label << '\n'; }
    else { ++failed; std::cout << "FAIL: " << label << '\n'; }
}
}

int main(int argc, char** argv) {
    QApplication app(argc, argv);
    using bar_menu_policy::OwnsMenuBar;
    Check(!OwnsMenuBar(nullptr, nullptr), "null owner and menu rejected");
    {
        QMainWindow owner;
        auto* bar = owner.menuBar();
        Check(!OwnsMenuBar(nullptr, bar), "null owner rejected");
        Check(!OwnsMenuBar(&owner, nullptr), "null menu rejected");
        Check(owner.menuWidget() == bar, "ordinary QMainWindow menu root is its bar");
        Check(OwnsMenuBar(&owner, bar), "ordinary direct menu accepted");
    }
    {
        QMainWindow owner;
        QPointer<QMenuBar> bar(owner.menuBar());
        bar->setObjectName(QStringLiteral("menuBar"));
        auto* wrapper = new QWidget(&owner);
        auto* layout = new QHBoxLayout(wrapper);
        layout->addWidget(bar.data());
        owner.setMenuBar(nullptr);
        owner.setMenuWidget(wrapper);
        Check(bar && owner.menuWidget() == wrapper, "native constructor wrapper sequence preserves original menu");
        Check(bar && bar->parentWidget() == wrapper, "native wrapper reparents original menu");
        Check(bar && bar->parentWidget() != &owner, "native wrapper reproduces direct parent zero");
        Check(bar && OwnsMenuBar(&owner, bar.data()), "native nested menu accepted by production policy");
        auto* inner = new QWidget(wrapper);
        bar->setParent(inner);
        Check(OwnsMenuBar(&owner, bar.data()), "deeper menu root descendant accepted");
        auto* unrelated = new QWidget(&owner);
        bar->setParent(unrelated);
        Check(!OwnsMenuBar(&owner, bar.data()), "owner descendant outside menu root rejected");
        bar->setParent(wrapper);
        Check(OwnsMenuBar(&owner, bar.data()), "returned menu root descendant accepted");
        QMainWindow other;
        Check(!OwnsMenuBar(&other, bar.data()), "different main window rejected");
        wrapper->setParent(nullptr);
        Check(!OwnsMenuBar(&owner, bar.data()), "detached menu root rejected");
        wrapper->setParent(&owner, Qt::Widget);
        Check(!OwnsMenuBar(&owner, bar.data()), "reattached child without menu root registration rejected");
        owner.setMenuWidget(wrapper);
        Check(OwnsMenuBar(&owner, bar.data()), "reattached owned menu root accepted");
        wrapper->setWindowFlags(Qt::Window);
        Check(!OwnsMenuBar(&owner, bar.data()), "floating menu root rejected");
    }
    {
        QMainWindow owner;
        auto* wrapper = new QWidget(&owner);
        owner.setMenuWidget(wrapper);
        auto* nestedOwner = new QMainWindow(wrapper);
        nestedOwner->setWindowFlags(Qt::Widget);
        auto* nestedBar = nestedOwner->menuBar();
        Check(nestedBar->window() == &owner, "embedded main window reproduces same top-level owner");
        Check(!OwnsMenuBar(&owner, nestedBar), "embedded other main window menu rejected");
    }
    {
        QMainWindow owner;
        auto* wrapper = new QWidget(&owner);
        owner.setMenuWidget(wrapper);
        QWidget* parent = wrapper;
        for (int i = 0; i < 61; ++i) parent = new QWidget(parent);
        auto* bar = new QMenuBar(parent);
        Check(OwnsMenuBar(&owner, bar), "bounded chain at 64 checked ancestors accepted");
        auto* extra = new QWidget(parent);
        bar->setParent(extra);
        Check(!OwnsMenuBar(&owner, bar), "excessive ancestor depth rejected");
    }
    std::cout << "NestedMenuOwnershipRegression: " << passed << " checks passed; "
              << failed << " failed. Own offscreen Qt objects only; editor not loaded.\n";
    return failed ? 1 : 0;
}
