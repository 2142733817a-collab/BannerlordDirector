#pragma once

#include "ResourcePicker.h"
#include <QtCore/QJsonArray>
#include <QtCore/QJsonObject>
#include <QtWidgets/QCheckBox>
#include <QtWidgets/QDoubleSpinBox>
#include <QtWidgets/QGroupBox>
#include <QtWidgets/QHeaderView>
#include <QtWidgets/QHBoxLayout>
#include <QtWidgets/QLabel>
#include <QtWidgets/QPushButton>
#include <QtWidgets/QTableWidget>
#include <QtWidgets/QVBoxLayout>
#include <stdexcept>

namespace bar_resources {

// A sequence follows the original scene Path's arc length. This widget does
// not create navigation points or call any engine APIs.
class RoutePlannerWidget final : public QGroupBox {
public:
    explicit RoutePlannerWidget(QWidget* parent = nullptr)
        : QGroupBox(QString::fromUtf8("路线与定时动作"), parent) {
        setObjectName(QStringLiteral("directorRoutePlanner"));
        auto* layout = new QVBoxLayout(this);
        auto* pathRow = new QHBoxLayout();
        pathRow->addWidget(new QLabel(QString::fromUtf8("场景 Path"), this));
        path_ = new ResourcePicker("directorRoutePath", this);
        pathRow->addWidget(path_, 1);
        layout->addLayout(pathRow);
        auto* explanation = new QLabel(QString::fromUtf8(
            "先用原版编辑器绘制 Path。行走段按整条路线的弧长百分比移动；原地段停留并播放动作。"), this);
        explanation->setWordWrap(true);
        layout->addWidget(explanation);
        table_ = new QTableWidget(0, 5, this);
        table_->setObjectName(QStringLiteral("directorRouteSteps"));
        table_->setHorizontalHeaderLabels(QStringList{
            QString::fromUtf8("类型"), QString::fromUtf8("目标 %"), QString::fromUtf8("时长（秒）"),
            QString::fromUtf8("动作"), QString::fromUtf8("循环")});
        table_->setSelectionBehavior(QAbstractItemView::SelectRows);
        table_->setSelectionMode(QAbstractItemView::SingleSelection);
        table_->setEditTriggers(QAbstractItemView::NoEditTriggers);
        table_->horizontalHeader()->setSectionResizeMode(QHeaderView::ResizeToContents);
        table_->horizontalHeader()->setSectionResizeMode(3, QHeaderView::Stretch);
        table_->setMinimumHeight(160);
        layout->addWidget(table_);
        auto* editRow = new QHBoxLayout();
        addWalking_ = Button("directorRouteAddWalking", "添加行走段", editRow);
        addStationary_ = Button("directorRouteAddStationary", "添加原地动作", editRow);
        auto* remove = Button("directorRouteRemove", "删除", editRow);
        auto* up = Button("directorRouteMoveUp", "上移", editRow);
        auto* down = Button("directorRouteMoveDown", "下移", editRow);
        layout->addLayout(editRow);
        auto* playback = new QHBoxLayout();
        play_ = Button("directorRoutePlay", "播放路线", playback);
        stop_ = Button("directorRouteStop", "停止路线", playback);
        layout->addLayout(playback);
        connect(addWalking_, &QPushButton::clicked, this, [this]() { AddWalkingStep(); });
        connect(addStationary_, &QPushButton::clicked, this, [this]() { AddStationaryStep(); });
        connect(remove, &QPushButton::clicked, this, [this]() { RemoveCurrentStep(); });
        connect(up, &QPushButton::clicked, this, [this]() { MoveCurrentStep(-1); });
        connect(down, &QPushButton::clicked, this, [this]() { MoveCurrentStep(1); });
    }

    ResourcePicker* PathPicker() const { return path_; }
    QVector<ResourcePicker*> AnimationPickers() const {
        QVector<ResourcePicker*> result;
        result.reserve(steps_.size());
        for (const Step& step : steps_) result.append(step.animation);
        return result;
    }
    QPushButton* PlayButton() const { return play_; }
    QPushButton* StopButton() const { return stop_; }
    QTableWidget* Table() const { return table_; }

    QJsonArray Plan() const {
        if (path_->SelectedId().isEmpty())
            throw std::runtime_error("请先选择当前场景的 Path。");
        if (steps_.isEmpty())
            throw std::runtime_error("请先添加行走段或原地动作。");
        QJsonArray result;
        for (const Step& step : steps_) {
            if (!step.restoreId.isEmpty() && step.animation->lineEdit()->text() == step.restoreInput)
                throw std::runtime_error("等待资源目录重新确认步骤动作。");
            const QString chosen = step.animation->SelectedId();
            if (chosen.isEmpty())
                throw std::runtime_error("请为每个步骤选择动作，或选择保持当前姿态。");
            QJsonObject value;
            value.insert(QStringLiteral("end_percent"), step.walking ? step.end->value() : -1.0);
            value.insert(QStringLiteral("duration"), step.duration->value());
            value.insert(QStringLiteral("animation"), chosen == QStringLiteral("__pose__") ? QString() : chosen);
            value.insert(QStringLiteral("loop"), step.loop->isChecked());
            result.append(value);
        }
        return result;
    }

    void ResetResources() {
        path_->Reset();
        animations_.clear();
        animationIds_.clear();
        steps_.clear();
        table_->setRowCount(0);
        UpdateAddButtons();
    }

    void AppendAnimation(const QString& id, const QString& name) {
        if (id.isEmpty() || animationIds_.contains(id) || id == QStringLiteral("__pose__")) return;
        animationIds_.insert(id, true);
        animations_.append(qMakePair(id, name));
        for (Step& step : steps_) {
            step.animation->Append(id, name);
            if (!step.restoreId.isEmpty()) {
                if (step.animation->lineEdit()->text() != step.restoreInput) {
                    step.restoreId.clear(); step.restoreInput.clear();
                } else if (step.restoreId == id) {
                    step.animation->SelectId(id);
                    step.restoreId.clear(); step.restoreInput.clear();
                }
            }
        }
    }

    void ResetAnimationsPreserveSteps() {
        animations_.clear(); animationIds_.clear();
        for (Step& step : steps_) {
            QString id = step.animation->SelectedId();
            const QString input = step.animation->lineEdit()->text();
            if (id.isEmpty() && !step.restoreId.isEmpty() && input == step.restoreInput) id = step.restoreId;
            step.animation->Reset();
            step.animation->Append(QStringLiteral("__pose__"), QString::fromUtf8("保持当前姿态"));
            if (id == QStringLiteral("__pose__")) {
                step.animation->SelectId(id); step.restoreId.clear(); step.restoreInput.clear();
            } else {
                step.animation->setCurrentIndex(-1); step.animation->lineEdit()->setText(input);
                step.restoreId = id; step.restoreInput = input;
            }
        }
    }

    bool AddWalkingStep() { return AddStep(true); }
    bool AddStationaryStep() { return AddStep(false); }
    bool RemoveCurrentStep() {
        const int row = table_->currentRow();
        if (row < 0 || row >= steps_.size()) return false;
        steps_.remove(row);
        table_->removeRow(row);
        if (!steps_.isEmpty()) table_->selectRow(qMin(row, steps_.size() - 1));
        UpdateAddButtons();
        return true;
    }
    bool MoveCurrentStep(int offset) {
        if (offset != -1 && offset != 1) return false;
        const int row = table_->currentRow();
        const int destination = row + offset;
        if (row < 0 || row >= steps_.size() || destination < 0 || destination >= steps_.size()) return false;
        const Values source = Capture(steps_[row]);
        const Values target = Capture(steps_[destination]);
        Apply(row, target);
        Apply(destination, source);
        table_->selectRow(destination);
        return true;
    }

private:
    struct Step {
        bool walking;
        QDoubleSpinBox* end;
        QDoubleSpinBox* duration;
        ResourcePicker* animation;
        QCheckBox* loop;
        QString restoreId;
        QString restoreInput;
    };
    struct Values {
        bool walking;
        double end;
        double duration;
        QString animationId;
        QString input;
        bool loop;
    };
    QPushButton* Button(const char* name, const char* text, QHBoxLayout* row) {
        auto* button = new QPushButton(QString::fromUtf8(text), this);
        button->setObjectName(QString::fromLatin1(name));
        row->addWidget(button);
        return button;
    }
    bool AddStep(bool walking) {
        if (steps_.size() >= 64) return false;
        const int row = steps_.size();
        table_->insertRow(row);
        table_->setItem(row, 0, new QTableWidgetItem());
        auto* end = new QDoubleSpinBox(table_);
        end->setRange(0.0, 100.0);
        end->setDecimals(1);
        auto* duration = new QDoubleSpinBox(table_);
        duration->setRange(0.1, 120.0);
        duration->setDecimals(2);
        duration->setValue(3.0);
        auto* animation = new ResourcePicker("directorRouteAnimation", table_);
        animation->Append(QStringLiteral("__pose__"), QString::fromUtf8("保持当前姿态"));
        animation->setToolTip(QString::fromUtf8("选择保持当前姿态时不切换动作；其他项播放对应资源。"));
        for (const auto& entry : animations_) animation->Append(entry.first, entry.second);
        auto* loop = new QCheckBox(table_);
        table_->setCellWidget(row, 1, end);
        table_->setCellWidget(row, 2, duration);
        table_->setCellWidget(row, 3, animation);
        table_->setCellWidget(row, 4, loop);
        steps_.append(Step{walking, end, duration, animation, loop, QString(), QString()});
        Apply(row, Values{walking, walking ? 100.0 : 0.0, 3.0, QStringLiteral("__pose__"), QString(), true});
        table_->selectRow(row);
        UpdateAddButtons();
        return true;
    }
    static Values Capture(const Step& step) {
        QString selected = step.animation->SelectedId();
        if (selected.isEmpty() && !step.restoreId.isEmpty() && step.animation->lineEdit()->text() == step.restoreInput)
            selected = step.restoreId;
        return Values{step.walking, step.end->value(), step.duration->value(),
            selected, step.animation->lineEdit()->text(), step.loop->isChecked()};
    }
    void Apply(int row, const Values& values) {
        Step& step = steps_[row];
        step.walking = values.walking;
        table_->item(row, 0)->setText(QString::fromUtf8(values.walking ? "行走" : "原地"));
        step.end->setEnabled(values.walking);
        step.end->setValue(values.end);
        step.duration->setValue(values.duration);
        step.restoreId.clear(); step.restoreInput.clear();
        if (!values.animationId.isEmpty() && step.animation->SelectId(values.animationId)) {}
        else {
            step.animation->setCurrentIndex(-1);
            step.animation->lineEdit()->setText(values.input);
            step.restoreId = values.animationId; step.restoreInput = values.input;
        }
        step.loop->setChecked(values.loop);
    }
    void UpdateAddButtons() {
        addWalking_->setEnabled(steps_.size() < 64);
        addStationary_->setEnabled(steps_.size() < 64);
    }

    ResourcePicker* path_ = nullptr;
    QTableWidget* table_ = nullptr;
    QPushButton* addWalking_ = nullptr;
    QPushButton* addStationary_ = nullptr;
    QPushButton* play_ = nullptr;
    QPushButton* stop_ = nullptr;
    QVector<Step> steps_;
    QVector<QPair<QString, QString>> animations_;
    QHash<QString, bool> animationIds_;
};

} // namespace bar_resources
