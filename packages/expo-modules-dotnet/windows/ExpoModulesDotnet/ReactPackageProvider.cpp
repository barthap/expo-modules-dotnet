#include "pch.h"

#include "ReactPackageProvider.h"
#if __has_include("ReactPackageProvider.g.cpp")
#include "ReactPackageProvider.g.cpp"
#endif

#include <NativeModules.h>

#include "ExpoModulesDotnetInstaller.h"
#include "ManagedViews.h"

using namespace winrt::Microsoft::ReactNative;

namespace winrt::ExpoModulesDotnet::implementation {

void ReactPackageProvider::CreatePackage(IReactPackageBuilder const &packageBuilder) noexcept
{
  AddAttributedModules(packageBuilder, true);
  expo::modules::dotnet::registerManagedViews(packageBuilder);
}

} // namespace winrt::ExpoModulesDotnet::implementation
