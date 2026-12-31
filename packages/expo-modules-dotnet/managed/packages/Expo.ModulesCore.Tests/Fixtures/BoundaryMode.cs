namespace Expo.ModulesCore.Tests.Fixtures;

/// <summary>What the two test switches of the native boundary do to this run.</summary>
// @ref docs/specs/hermes-testhost.md "No-Batch Entries Test Switch"
internal static class BoundaryMode
{
#if ALL_VALUE_SLOTS
  public const bool PlainSlots = false;
#else
  public const bool PlainSlots = true;
#endif

  public static bool BatchEntries { get; } =
      Environment.GetEnvironmentVariable("EXPO_JSI_TESTHOST_NO_BATCH_ENTRIES") != "1";

  /// <summary>Whether a plain record field crosses without a value handle.</summary>
  public static bool PlainFieldsHaveNoHandle => PlainSlots && BatchEntries;
}
