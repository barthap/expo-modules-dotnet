#pragma once

#include <cstdint>
#include <memory>
#include <mutex>
#include <optional>
#include <stdexcept>
#include <string>
#include <utility>
#include <vector>

#include <jsi/jsi.h>

#include "RuntimeState.h"
#include "expo_jsi.h"

namespace expo::dotnet {

struct RecordField {
  std::string name;
  // An expo_jsi_slot_tag.
  uint32_t kind;
  bool acceptsUndefined;
  bool acceptsNull;
  // The numbers of the kind NUMBER that managed code accepts. Without a value, all of them.
  std::optional<expo_jsi_number_range> range;
};

using RecordSchema = std::vector<RecordField>;

// The schemas of the process. It has names as text only, so it belongs to no runtime.
class RecordSchemaRegistry final {
public:
  static RecordSchemaRegistry &shared()
  {
    // Never destroyed: a runtime can use it while static destructors run.
    static auto *registry = new RecordSchemaRegistry();
    return *registry;
  }

  // The id is the index plus 1, so 0 is never an id.
  uint32_t add(RecordSchema schema)
  {
    auto stored = std::make_unique<const RecordSchema>(std::move(schema));
    std::lock_guard<std::mutex> lock(mutex_);
    schemas_.push_back(std::move(stored));
    return static_cast<uint32_t>(schemas_.size());
  }

  const RecordSchema &get(uint32_t id) const
  {
    std::lock_guard<std::mutex> lock(mutex_);
    if (id == 0 || id > schemas_.size()) {
      throw std::invalid_argument("Record schema is unknown.");
    }
    // A schema never moves and is never removed.
    return *schemas_[id - 1];
  }

private:
  RecordSchemaRegistry() = default;

  mutable std::mutex mutex_;
  std::vector<std::unique_ptr<const RecordSchema>> schemas_;
};

struct NamedField {
  jsi::PropNameID name;
  // In the registry, which never moves or removes it.
  const RecordField &field;
};

// The fields of a schema with the names of one runtime.
struct RecordNames {
  explicit RecordNames(PropertyNameCounters &counters)
    : counters(counters)
  {
  }
  RecordNames(const RecordNames &) = delete;
  RecordNames &operator=(const RecordNames &) = delete;
  ~RecordNames()
  {
    counters.destroyed.fetch_add(static_cast<uint32_t>(fields.size()), std::memory_order_relaxed);
  }

  // RuntimeState owns them. It lives longer than each table and each running entry.
  PropertyNameCounters &counters;
  std::vector<NamedField> fields;
};

// The property names of one runtime, one row for each schema that it used. A reader
// holds the pointer to its row: JavaScript that runs in a property read or write can
// add rows, and it can end the runtime, which releases this table.
// @ref docs/specs/ownership-and-scoped-refs.md "Property Names Belong To Their Runtime"
class PropertyNameTable final : public LongLivedObject {
public:
  explicit PropertyNameTable(PropertyNameCounters &counters)
    : counters_(counters),
      rows_(new Rows())
  {
  }

  // Frees only a table without names: one that could not join the runtime, because a
  // teardown was faster.
  ~PropertyNameTable() override
  {
    if (rows_ != nullptr && rows_->empty()) {
      delete rows_;
    }
  }

  PropertyNameTable(const PropertyNameTable &) = delete;
  PropertyNameTable &operator=(const PropertyNameTable &) = delete;

  // In a callback of the runtime only.
  std::shared_ptr<const RecordNames> find(jsi::Runtime &runtime, uint32_t schemaId)
  {
    if (rows_ == nullptr) {
      return nullptr;
    }
    if (schemaId < rows_->size() && (*rows_)[schemaId] != nullptr) {
      return (*rows_)[schemaId];
    }
    const auto &schema = RecordSchemaRegistry::shared().get(schemaId);
    auto names = std::make_shared<RecordNames>(counters_);
    names->fields.reserve(schema.size());
    for (const auto &field : schema) {
      names->fields.push_back(
        {jsi::PropNameID::forUtf8(runtime, field.name), field});
      counters_.created.fetch_add(1, std::memory_order_relaxed);
    }
    if (rows_->size() <= schemaId) {
      rows_->resize(schemaId + 1);
    }
    (*rows_)[schemaId] = names;
    return names;
  }

  // On the JavaScript thread, while JSI is valid.
  void release(jsi::Runtime &) noexcept override
  {
    delete rows_;
    rows_ = nullptr;
    counters_.tablesReleased.fetch_add(1, std::memory_order_relaxed);
  }

  // On any thread, also while the JavaScript thread uses a row. JSI is no longer valid,
  // so nothing may destroy a name. The rows stay in memory, and nothing reads or frees
  // them after this.
  void abandon() noexcept override
  {
    counters_.tablesAbandoned.fetch_add(1, std::memory_order_relaxed);
  }

private:
  // The index is the schema id.
  using Rows = std::vector<std::shared_ptr<const RecordNames>>;

  // RuntimeState owns both.
  PropertyNameCounters &counters_;
  // Not a smart pointer, because only release() may destroy the names.
  Rows *rows_;
};

} // namespace expo::dotnet
