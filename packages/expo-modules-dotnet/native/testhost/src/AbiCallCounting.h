#pragma once

#include <expo_jsi.h>

#include <cstdint>

// Counts the calls that managed code makes through one API table. Swaps the entries of the table
// for wrappers only while counting is on, so a timed run pays nothing for it. The exception is the
// entries that managed code copies when the runtime starts.
// @ref docs/specs/hermes-testhost.md "ABI Call Counter"
namespace expo::dotnet::testhost {

// Wraps the entries that managed code copies. Call it before managed code gets the table.
void wrapCopiedAbiEntries(expo_jsi_api &table);

// Replaces every other entry of `table` with a counting wrapper around the entry it holds now.
void startAbiCallCounting(expo_jsi_api &table);

// Puts the entries back that `startAbiCallCounting` replaced.
void stopAbiCallCounting(expo_jsi_api &table);

uint32_t abiCallCount();

void resetAbiCallCount();

}  // namespace expo::dotnet::testhost
