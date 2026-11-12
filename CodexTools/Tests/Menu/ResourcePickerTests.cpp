#include "../../Source/Native/ResourcePicker.h"
#include "../../Source/Native/CharacterComposerWidget.h"
#include "../../Source/Native/RoutePlannerWidget.h"
#include <QtCore/QMetaObject>
#include <QtWidgets/QApplication>
#include <cstdio>
#include <cstdlib>

namespace {
int checks = 0;
void Check(bool condition, const char* description) {
    ++checks;
    if (!condition) {
        std::fprintf(stderr, "FAIL: %s\n", description);
        std::exit(1);
    }
}
QString S(const char* value) { return QString::fromUtf8(value); }
template<typename Action> bool Throws(Action action) {
    try { action(); return false; }
    catch (const std::runtime_error&) { return true; }
}
}

int main(int argc, char** argv) {
    QApplication application(argc, argv);
    using bar_resources::ResourcePicker;
    ResourcePicker picker("testResourcePicker");
    Check(picker.ResourceCount() == 0 && picker.SelectedId().isEmpty(), "empty catalog has no selected identity");
    Check(picker.currentIndex() == -1 && picker.lineEdit()->text().isEmpty(), "empty search shows placeholder");
    Check(picker.styleSheet().isEmpty(), "picker preserves native host styling");
    Check(picker.insertPolicy() == QComboBox::NoInsert, "unknown input cannot extend catalog");
    picker.Append(S("anim_idle"), S("Stand idle"));
    picker.Append(S("anim_walk"), S("Slow walking"));
    picker.Append(S("anim_run"), S("Run fast"));
    Check(picker.ResourceCount() == 3 && picker.currentIndex() == -1, "incremental catalog stays unselected");
    Check(picker.SelectedId().isEmpty(), "append cannot silently choose first resource");
    Check(picker.SelectId(S("anim_walk")), "select exact hidden identity");
    Check(picker.SelectedId() == S("anim_walk"), "selected row returns resource id");
    Check(picker.lineEdit()->text() == S("Slow walking"), "people see resource name");
    picker.lineEdit()->setText(S("No such animation"));
    Check(picker.SelectedId().isEmpty(), "unknown typed name cannot replay stale selection");
    picker.Append(S("anim_jump"), S("Jump"));
    Check(picker.lineEdit()->text() == S("No such animation") && picker.SelectedId().isEmpty(), "append preserves unknown input without stale identity");
    picker.lineEdit()->setText(S("Stand idle"));
    Check(picker.SelectedId() == S("anim_idle"), "known unique typed name resolves exact id");
    picker.SelectId(S("anim_walk"));
    picker.Append(S("anim_walk_alt"), S("Slow walking"));
    Check(picker.SelectedId() == S("anim_walk"), "selected identity survives duplicate name relabeling");
    Check(picker.lineEdit()->text() == S("Slow walking [anim_walk]"), "duplicate names display id disambiguation");
    Check(picker.itemText(picker.findData(S("anim_walk_alt"))) == S("Slow walking [anim_walk_alt]"), "both duplicate names are disambiguated");
    picker.lineEdit()->setText(S("Slow walking"));
    Check(picker.SelectedId().isEmpty(), "ambiguous typed name cannot choose arbitrary resource");
    picker.lineEdit()->setText(S("Slow walking [anim_walk_alt]"));
    Check(picker.SelectedId() == S("anim_walk_alt"), "disambiguated displayed name chooses exact duplicate id");
    picker.Append(S("anim_walk_alt"), S("Replacement name"));
    Check(picker.ResourceCount() == 5, "exact duplicate ids are stable deduplicated");
    Check(picker.itemText(picker.findData(S("anim_walk_alt"))) == S("Slow walking [anim_walk_alt]"), "duplicate id preserves first catalog name");
    picker.SelectId(S("anim_idle"));
    picker.Append(S("anim_wave"), S("Wave"));
    Check(picker.SelectedId() == S("anim_idle") && picker.lineEdit()->text() == S("Stand idle"), "catalog page preserves current selection");
    picker.lineEdit()->setText(S("Wa"));
    picker.Append(S("anim_wade"), S("Wade in water"));
    Check(picker.lineEdit()->text() == S("Wa") && picker.SelectedId().isEmpty(), "catalog page preserves partial search");
    Check(picker.completer()->filterMode() == Qt::MatchContains && picker.completer()->caseSensitivity() == Qt::CaseInsensitive, "completion uses case insensitive contains");
    picker.completer()->setCompletionPrefix(S("ALK"));
    Check(picker.completer()->completionCount() == 2, "contains search reaches name substrings");
    QModelIndex completionIndex;
    for (int row = 0; row < picker.completer()->completionCount(); ++row) {
        const auto candidate = picker.completer()->completionModel()->index(row, 0);
        if (candidate.data(Qt::UserRole).toString() == S("anim_walk_alt")) completionIndex = candidate;
    }
    Check(completionIndex.isValid(), "completion model carries hidden exact id");
    const QString completionLabel = completionIndex.data(Qt::DisplayRole).toString();
    Check(QMetaObject::invokeMethod(picker.completer(), "activated", Qt::DirectConnection,
        Q_ARG(QString, completionLabel)), "completion activation dispatches");
    Check(picker.SelectedId() == S("anim_walk_alt") && picker.currentIndex() == picker.findData(S("anim_walk_alt")), "completion maps filtered row to underlying resource row");
    Check(!picker.SelectId(S("missing")) && picker.SelectedId().isEmpty() && picker.currentIndex() == -1, "invalid programmatic selection clears old identity");
    picker.Reset();
    Check(picker.ResourceCount() == 0 && picker.SelectedId().isEmpty() && picker.lineEdit()->text().isEmpty(), "scene reset clears all resources and input");
    picker.Append(S("__keep__"), S("Keep equipment"));
    picker.Append(S("__none__"), S("No equipment"));
    picker.SelectId(S("__keep__"));
    Check(picker.SelectedId() == S("__keep__"), "fixed original equipment option preserves sentinel id");
    picker.SelectId(S("__none__"));
    Check(picker.SelectedId() == S("__none__"), "fixed empty equipment option preserves sentinel id");
    picker.Reset();
    picker.Append(S("a"), S("Same"));
    picker.Append(S("literal"), S("Same [a]"));
    picker.SelectId(S("a"));
    picker.Append(S("b"), S("Same"));
    Check(picker.SelectedId() == S("a"), "decorated name collision preserves selected resource");
    Check(picker.itemText(0) != picker.itemText(1) && picker.itemText(0) != picker.itemText(2) && picker.itemText(1) != picker.itemText(2), "decorated resource names remain unique");
    picker.Append(S("nameless"), QString());
    picker.SelectId(S("nameless"));
    Check(picker.SelectedId() == S("nameless") && picker.lineEdit()->text() == S("nameless"), "nameless resource has usable id fallback");
    picker.Append(QString(), S("Invalid"));
    Check(picker.ResourceCount() == 4, "empty resource id is not selectable");

    bar_resources::CharacterComposerWidget composer;
    Check(composer.Character()->ResourceCount() == 0, "character composer starts without invented characters");
    const char* equipmentSlots[] = {"head", "body", "leg", "gloves", "cape", "weapon0", "weapon1", "weapon2", "weapon3"};
    for (const char* slot : equipmentSlots) {
        const auto* equipment = composer.Equipment(slot);
        Check(equipment && equipment->ResourceCount() == 2 && equipment->SelectedId() == S("__keep__"), "every equipment slot has original and empty choices");
    }
    Check(composer.Equipment("unknown") == nullptr, "unknown equipment slot fails closed");
    Check(composer.CreateButton()->objectName() == S("directorCreateCharacter"), "create action has stable wiring name");
    Check(composer.PlacementPicker()->objectName() == S("directorCharacterPlacement") && composer.PlacementPicker()->count() == 3 &&
        composer.PlacementPicker()->currentData().toString() == S("camera_ground"), "character placement uses native dropdown and camera ground default");
    Check(composer.PlacementPicker()->itemData(1).toString() == S("camera_center") && composer.PlacementPicker()->itemData(2).toString() == S("selected_anchor"),
        "placement dropdown retains exact hidden supported ids");
    composer.SetSkeleton(S("human_skeleton"));
    Check(composer.SkeletonLabel()->text().contains(S("human_skeleton")), "skeleton label reflects automatic character binding");
    composer.Character()->Append(S("character_a"), S("Person"));
    composer.Character()->SelectId(S("character_a"));
    composer.Equipment("body")->Append(S("armor_a"), S("Armor"));
    composer.Equipment("body")->SelectId(S("armor_a"));
    composer.PlacementPicker()->setCurrentIndex(2);
    composer.ResetResources();
    Check(composer.Character()->SelectedId().isEmpty() && composer.Equipment("body")->ResourceCount() == 2 && composer.Equipment("body")->SelectedId() == S("__keep__"), "composer scene reset clears resources and restores fixed equipment defaults");
    Check(!composer.SkeletonLabel()->text().contains(S("human_skeleton")), "composer reset clears old skeleton binding label");
    Check(composer.PlacementPicker()->currentData().toString() == S("camera_ground"), "scene reset returns placement to camera ground default");
    Check(composer.styleSheet().isEmpty() && composer.CreateButton()->styleSheet().isEmpty(), "composer uses host Qt style");

    bar_resources::RoutePlannerWidget route;
    Check(route.Table()->rowCount() == 0 && route.AnimationPickers().isEmpty(), "route starts without invented steps");
    Check(Throws([&route]() { route.Plan(); }), "empty route cannot play");
    route.PathPicker()->Append(S("scene_path_7"), S("Garden Path"));
    route.PathPicker()->SelectId(S("scene_path_7"));
    Check(route.PathPicker()->SelectedId() == S("scene_path_7"), "route path stores exact scene path id");
    Check(Throws([&route]() { route.Plan(); }), "selected path still requires steps");
    route.AppendAnimation(S("walk_id"), S("Walk"));
    route.AppendAnimation(S("wave_id"), S("Wave"));
    Check(route.AddWalkingStep() && route.AddStationaryStep(), "walking and stationary rows can be added");
    Check(route.Table()->rowCount() == 2 && route.AnimationPickers().size() == 2, "route exposes animation selectors in playback order");
    QJsonArray plan = route.Plan();
    Check(plan.at(0).toObject().value(S("end_percent")).toDouble() == 100.0 && plan.at(1).toObject().value(S("end_percent")).toDouble() == -1.0, "walking uses arc percent and stationary uses sentinel");
    Check(plan.at(0).toObject().value(S("duration")).toDouble() == 3.0 && plan.at(1).toObject().value(S("duration")).toDouble() == 3.0, "default step duration is three seconds");
    Check(plan.at(0).toObject().value(S("animation")).toString().isEmpty(), "keep current pose emits no new animation");
    route.AnimationPickers().at(0)->SelectId(S("walk_id"));
    route.AnimationPickers().at(1)->SelectId(S("wave_id"));
    qobject_cast<QDoubleSpinBox*>(route.Table()->cellWidget(0, 1))->setValue(25.0);
    qobject_cast<QDoubleSpinBox*>(route.Table()->cellWidget(1, 2))->setValue(7.5);
    qobject_cast<QCheckBox*>(route.Table()->cellWidget(1, 4))->setChecked(false);
    plan = route.Plan();
    Check(plan.at(0).toObject().value(S("animation")).toString() == S("walk_id") && plan.at(1).toObject().value(S("animation")).toString() == S("wave_id"), "route plan serializes exact selected animation ids");
    Check(plan.at(0).toObject().value(S("end_percent")).toDouble() == 25.0 && plan.at(1).toObject().value(S("duration")).toDouble() == 7.5 && !plan.at(1).toObject().value(S("loop")).toBool(), "route retains target duration and loop options");
    route.Table()->selectRow(1);
    Check(route.MoveCurrentStep(-1), "selected route step moves up");
    plan = route.Plan();
    Check(plan.at(0).toObject().value(S("animation")).toString() == S("wave_id") && plan.at(0).toObject().value(S("end_percent")).toDouble() == -1.0 && plan.at(0).toObject().value(S("duration")).toDouble() == 7.5, "moving step preserves stationary type and timing");
    Check(plan.at(1).toObject().value(S("animation")).toString() == S("walk_id") && plan.at(1).toObject().value(S("end_percent")).toDouble() == 25.0, "moving step preserves displaced walking target");
    Check(!route.MoveCurrentStep(-1) && !route.MoveCurrentStep(2), "route move rejects bounds and invalid offsets");
    route.AnimationPickers().at(0)->lineEdit()->setText(S("Unrecognized gesture"));
    Check(Throws([&route]() { route.Plan(); }), "unknown route animation cannot replay selected id");
    route.AppendAnimation(S("new_id"), S("New gesture"));
    Check(route.AnimationPickers().at(0)->lineEdit()->text() == S("Unrecognized gesture") && route.AnimationPickers().at(1)->SelectedId() == S("walk_id"), "animation catalog paging preserves each route row input and selection");
    route.Table()->selectRow(0);
    Check(route.MoveCurrentStep(1) && route.AnimationPickers().at(1)->lineEdit()->text() == S("Unrecognized gesture"), "moving partial search preserves unknown input");
    route.AnimationPickers().at(1)->SelectId(S("wave_id"));
    route.Table()->selectRow(1);
    Check(route.RemoveCurrentStep() && route.Table()->rowCount() == 1, "selected route step is removed");
    Check(route.Plan().at(0).toObject().value(S("animation")).toString() == S("walk_id"), "remove preserves surviving step identity");
    route.ResetAnimationsPreserveSteps();
    Check(route.Table()->rowCount() == 1 && route.AnimationPickers().at(0)->lineEdit()->text() == S("Walk") && route.AnimationPickers().at(0)->SelectedId().isEmpty(), "directory reset preserves step and displayed choice while awaiting exact id");
    Check(Throws([&route]() { route.Plan(); }), "unconfirmed old route animation cannot execute during reload");
    route.AddStationaryStep();
    Check(route.AnimationPickers().at(1)->ResourceCount() == 1, "new step cannot resurrect old animation cache after reload");
    route.AppendAnimation(S("wave_id"), S("Wave"));
    Check(route.AnimationPickers().at(0)->SelectedId().isEmpty(), "unrelated resource page cannot restore old animation identity");
    route.AppendAnimation(S("walk_id"), S("Walk renamed"));
    Check(route.AnimationPickers().at(0)->SelectedId() == S("walk_id") && route.Plan().at(0).toObject().value(S("end_percent")).toDouble() == 25.0, "catalog return restores exact id and preserves target percent despite renamed label");
    route.AnimationPickers().at(0)->lineEdit()->setText(S("Unknown typed gesture"));
    route.ResetAnimationsPreserveSteps();
    route.AppendAnimation(S("walk_id"), S("Walk renamed"));
    Check(route.AnimationPickers().at(0)->lineEdit()->text() == S("Unknown typed gesture") && route.AnimationPickers().at(0)->SelectedId().isEmpty(), "directory reload preserves unknown input without granting previous identity");
    route.PathPicker()->lineEdit()->setText(S("Unknown Path"));
    Check(Throws([&route]() { route.Plan(); }), "unknown path cannot reuse stale scene path selection");
    route.ResetResources();
    Check(route.PathPicker()->SelectedId().isEmpty() && route.Table()->rowCount() == 0 && route.AnimationPickers().isEmpty(), "scene reset clears path and all route steps");
    for (int row = 0; row < 64; ++row) route.AddWalkingStep();
    Check(route.Table()->rowCount() == 64 && !route.AddWalkingStep() && !route.AddStationaryStep(), "route is bounded at sixty four steps");
    Check(!route.findChild<QPushButton*>(S("directorRouteAddWalking"))->isEnabled() && !route.findChild<QPushButton*>(S("directorRouteAddStationary"))->isEnabled(), "add controls disable at route limit");
    route.Table()->selectRow(63);
    route.RemoveCurrentStep();
    Check(route.findChild<QPushButton*>(S("directorRouteAddWalking"))->isEnabled(), "remove reopens bounded route capacity");
    Check(route.PlayButton()->objectName() == S("directorRoutePlay") && route.StopButton()->objectName() == S("directorRouteStop") && route.PathPicker()->objectName() == S("directorRoutePath"), "route playback wiring names are stable");
    Check(route.styleSheet().isEmpty() && route.Table()->styleSheet().isEmpty(), "route uses native Qt style");
    std::printf("PASS: %d resource picker, character composer, and route planner checks\n", checks);
    return 0;
}
