import type { ExpoConstants } from 'expo-constants-dotnet';

// Phones have no .NET constants module. This type import is erased, so the
// phone bundle does not load `expo-constants-dotnet`.
const dotnetConstants = null as ExpoConstants | null;

export default dotnetConstants;
