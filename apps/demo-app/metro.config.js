const path = require('path');
const { makeMetroConfig } = require('expo-desktop-metro-config');
const { withDotnetModules } = require('expo-modules-dotnet/metro');

const config = makeMetroConfig(__dirname);
const { resolveRequest } = config.resolver;

// The "*" peers of expo-modules-dotnet make pnpm install a newer React Native
// for that package. On phones, its imports must reach the app's copy. macOS and
// Windows already redirect `react-native` to their own package.
config.resolver.resolveRequest = (context, moduleName, platform) => {
  const isPhoneReactNative =
    (platform === 'android' || platform === 'ios') && /^react-native($|\/)/.test(moduleName);
  const origin = isPhoneReactNative
    ? { ...context, originModulePath: path.join(__dirname, 'package.json') }
    : context;
  return (resolveRequest ?? context.resolveRequest)(origin, moduleName, platform);
};

// On Windows, upstream expo-asset and expo-constants reach the .NET modules
// instead of the expo-desktop stubs. Other platforms resolve unchanged.
module.exports = withDotnetModules(config, {
  substitute: ['expo-asset', 'expo-constants'],
});
