cmake_minimum_required(VERSION 3.22.1)
project(expo-modules-dotnet)

find_package(fbjni REQUIRED CONFIG)
find_package(ReactAndroid REQUIRED CONFIG)
find_library(log-lib log)

add_library(
  expo-modules-dotnet SHARED
  ExpoModulesDotnetBindingsInstaller.cpp
  ${ADAPTER_ROOT}/native/packages/jsi/src/LongLivedObjectCollection.cpp
  ${ADAPTER_ROOT}/native/packages/jsi/src/RuntimeState.cpp
  ${ADAPTER_ROOT}/native/packages/jsi/src/ExpoJsiBridge.cpp
  ${ADAPTER_ROOT}/native/packages/jsi/src/ReactNativeRuntimeConnector.cpp)

# cmake-format: off
# @ref docs/specs/dotnet-autolinking.md "Android Adapter Uses The React Native Of The App"
# cmake-format: on
target_include_directories(
  expo-modules-dotnet PRIVATE ${ADAPTER_ROOT}/native/include
                              ${ADAPTER_ROOT}/native/packages/jsi/include)

target_compile_definitions(expo-modules-dotnet PRIVATE FOLLY_NO_CONFIG=1)

target_link_libraries(expo-modules-dotnet fbjni::fbjni ReactAndroid::jsi
                      ReactAndroid::reactnative ${log-lib})
