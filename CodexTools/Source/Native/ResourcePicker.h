#pragma once

#include <QtCore/QHash>
#include <QtCore/QSignalBlocker>
#include <QtCore/QVector>
#include <QtWidgets/QComboBox>
#include <QtWidgets/QCompleter>
#include <QtWidgets/QLineEdit>

namespace bar_resources {

// The visible name is for people; the item data is the exact resource identity.
// Editable search text never grants the previously selected resource identity.
class ResourcePicker final : public QComboBox {
public:
    explicit ResourcePicker(const char* objectName, QWidget* parent = nullptr)
        : QComboBox(parent) {
        setObjectName(QString::fromLatin1(objectName));
        setEditable(true);
        setInsertPolicy(QComboBox::NoInsert);
        setMaxVisibleItems(18);
        setSizeAdjustPolicy(QComboBox::AdjustToMinimumContentsLengthWithIcon);
        setMinimumContentsLength(18);
        lineEdit()->setPlaceholderText(QString::fromUtf8("展开选择，或输入名称筛选"));
        auto* completion = new QCompleter(model(), this);
        completion->setCompletionColumn(0);
        completion->setCaseSensitivity(Qt::CaseInsensitive);
        completion->setFilterMode(Qt::MatchContains);
        completion->setCompletionMode(QCompleter::PopupCompletion);
        completion->setModelSorting(QCompleter::UnsortedModel);
        setCompleter(completion);
        connect(completion,
            static_cast<void (QCompleter::*)(const QString&)>(&QCompleter::activated),
            this, [this](const QString& label) {
                // Completion proxy indexes may be invalidated by Qt's own
                // activation handlers. The unique label remains value-stable.
                const auto row = labelRows_.constFind(label);
                if (row != labelRows_.cend()) SelectId(entries_[row.value()].id);
            });
        setCurrentIndex(-1);
    }

    void Reset() {
        const QSignalBlocker comboSignals(this);
        const QSignalBlocker editSignals(lineEdit());
        clear();
        entries_.clear();
        idRows_.clear();
        nameRows_.clear();
        labelRows_.clear();
        setCurrentIndex(-1);
        lineEdit()->clear();
    }

    void Append(const QString& id, const QString& name) {
        if (id.isEmpty() || idRows_.contains(id)) return;
        const QString selected = SelectedId();
        const QString input = lineEdit()->text();
        const QSignalBlocker comboSignals(this);
        const QSignalBlocker editSignals(lineEdit());
        const int row = entries_.size();
        const QString displayName = name.isEmpty() ? id : name;
        entries_.append(Entry{id, displayName, QString()});
        idRows_.insert(id, row);
        nameRows_[displayName].append(row);
        addItem(QString(), id);
        setItemData(row, displayName, Qt::UserRole + 1);

        // Only same-name rows need relabeling. This keeps catalog paging cheap.
        const auto rows = nameRows_.value(displayName);
        for (int groupRow : rows) {
            const QString oldLabel = entries_[groupRow].label;
            if (!oldLabel.isEmpty()) labelRows_.remove(oldLabel);
        }
        for (int groupRow : rows) {
            Entry& entry = entries_[groupRow];
            QString label = entry.name;
            if (rows.size() > 1) label += QStringLiteral(" [") + entry.id + QLatin1Char(']');
            // A resource name can itself look like another row's decorated name.
            // Retain a unique label even for that case, without changing its ID.
            while (labelRows_.contains(label))
                label += QStringLiteral(" [") + entry.id + QLatin1Char(']');
            entry.label = label;
            labelRows_.insert(label, groupRow);
            setItemText(groupRow, label);
        }
        if (!selected.isEmpty()) SelectId(selected);
        else {
            setCurrentIndex(-1);
            lineEdit()->setText(input);
        }
    }

    QString SelectedId() const {
        const QString text = lineEdit()->text();
        if (text.isEmpty()) return QString();
        const int row = currentIndex();
        if (row >= 0 && row < entries_.size() && text == itemText(row))
            return entries_[row].id;
        const auto label = labelRows_.constFind(text);
        if (label != labelRows_.cend()) return entries_[label.value()].id;
        const auto namedRows = nameRows_.constFind(text);
        if (namedRows != nameRows_.cend() && namedRows.value().size() == 1)
            return entries_[namedRows.value().first()].id;
        return QString();
    }

    bool SelectId(const QString& id) {
        const auto row = idRows_.constFind(id);
        if (row == idRows_.cend()) {
            setCurrentIndex(-1);
            lineEdit()->clear();
            return false;
        }
        setCurrentIndex(row.value());
        lineEdit()->setText(itemText(row.value()));
        return true;
    }

    int ResourceCount() const { return entries_.size(); }

private:
    struct Entry { QString id; QString name; QString label; };
    QVector<Entry> entries_;
    QHash<QString, int> idRows_;
    QHash<QString, QVector<int>> nameRows_;
    QHash<QString, int> labelRows_;
};

} // namespace bar_resources
