#pragma once

#include "ResourcePicker.h"
#include <QtWidgets/QGridLayout>
#include <QtWidgets/QLabel>
#include <QtWidgets/QPushButton>
#include <QtWidgets/QVBoxLayout>

namespace bar_resources {

// Native Qt controls only. The panel supplies the catalogs and engine commands.
class CharacterComposerWidget final : public QWidget {
public:
    explicit CharacterComposerWidget(QWidget* parent = nullptr) : QWidget(parent) {
        setObjectName(QStringLiteral("directorCharacterComposer"));
        auto* layout = new QVBoxLayout(this);
        auto* grid = new QGridLayout();
        character_ = new ResourcePicker("directorCharacterResource", this);
        grid->addWidget(new QLabel(QString::fromUtf8("人物"), this), 0, 0);
        grid->addWidget(character_, 0, 1, 1, 3);
        skeleton_ = new QLabel(this);
        skeleton_->setObjectName(QStringLiteral("directorCharacterSkeleton"));
        skeleton_->setWordWrap(true);
        grid->addWidget(skeleton_, 1, 0, 1, 4);
        AddEquipment(grid, "head", "directorEquipmentHead", "头部", 2, 0);
        AddEquipment(grid, "body", "directorEquipmentBody", "身体", 2, 2);
        AddEquipment(grid, "leg", "directorEquipmentLeg", "腿部", 3, 0);
        AddEquipment(grid, "gloves", "directorEquipmentGloves", "手部", 3, 2);
        AddEquipment(grid, "cape", "directorEquipmentCape", "披肩", 4, 0);
        AddEquipment(grid, "weapon0", "directorEquipmentWeapon0", "武器 1", 5, 0);
        AddEquipment(grid, "weapon1", "directorEquipmentWeapon1", "武器 2", 5, 2);
        AddEquipment(grid, "weapon2", "directorEquipmentWeapon2", "武器 3", 6, 0);
        AddEquipment(grid, "weapon3", "directorEquipmentWeapon3", "武器 4", 6, 2);
        placement_ = new QComboBox(this);
        placement_->setObjectName(QStringLiteral("directorCharacterPlacement"));
        placement_->addItem(QString::fromUtf8("镜头正下方"), QStringLiteral("camera_ground"));
        placement_->addItem(QString::fromUtf8("视口中央"), QStringLiteral("camera_center"));
        placement_->addItem(QString::fromUtf8("选中对象旁边"), QStringLiteral("selected_anchor"));
        placement_->setToolTip(QString::fromUtf8("镜头正下方：落在镜头下方地面；视口中央：沿视口中心定位；选中对象旁边：使用当前场景选中对象作为位置参照。"));
        grid->addWidget(new QLabel(QString::fromUtf8("生成位置"), this), 7, 0);
        grid->addWidget(placement_, 7, 1, 1, 3);
        layout->addLayout(grid);
        create_ = new QPushButton(QString::fromUtf8("创建人物"), this);
        create_->setObjectName(QStringLiteral("directorCreateCharacter"));
        layout->addWidget(create_);
        ResetResources();
    }

    ResourcePicker* Character() const { return character_; }
    ResourcePicker* Equipment(const char* slot) const {
        return equipment_.value(QString::fromLatin1(slot), nullptr);
    }
    QLabel* SkeletonLabel() const { return skeleton_; }
    QPushButton* CreateButton() const { return create_; }
    QComboBox* PlacementPicker() const { return placement_; }

    void ResetResources() {
        character_->Reset();
        for (ResourcePicker* picker : equipment_) {
            picker->Reset();
            picker->Append(QStringLiteral("__keep__"), QString::fromUtf8("沿用人物原装备"));
            picker->Append(QStringLiteral("__none__"), QString::fromUtf8("不装备"));
            picker->SelectId(QStringLiteral("__keep__"));
        }
        SetSkeleton(QString());
        placement_->setCurrentIndex(0);
    }

    void SetSkeleton(const QString& skeleton) {
        skeleton_->setText(skeleton.isEmpty()
            ? QString::fromUtf8("骨骼：选择人物后自动匹配")
            : QString::fromUtf8("骨骼：") + skeleton);
    }

private:
    void AddEquipment(QGridLayout* grid, const char* slot, const char* objectName,
        const char* label, int row, int column) {
        auto* picker = new ResourcePicker(objectName, this);
        equipment_.insert(QString::fromLatin1(slot), picker);
        grid->addWidget(new QLabel(QString::fromUtf8(label), this), row, column);
        grid->addWidget(picker, row, column + 1);
    }

    ResourcePicker* character_ = nullptr;
    QHash<QString, ResourcePicker*> equipment_;
    QLabel* skeleton_ = nullptr;
    QPushButton* create_ = nullptr;
    QComboBox* placement_ = nullptr;
};

} // namespace bar_resources
