// React Native 0.89 moved this header. The old one only adds a #warning, which MSVC does not
// accept.
#if __has_include(<react/utils/ReactNativeVersion.h>)
#include <react/utils/ReactNativeVersion.h>
#else
#include <cxxreact/ReactNativeVersion.h>
#endif

static_assert(REACT_NATIVE_VERSION_MAJOR >= 0);
