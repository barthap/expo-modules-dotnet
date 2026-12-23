import { Platform } from 'react-native';

export const colors = {
  background: '#f4f6f1',
  border: '#cfd8dc',
  title: '#24515c',
  subtitle: '#5b6170',
  label: '#716033',
  text: '#111827',
  button: '#24515c',
  buttonPressed: '#183a42',
  buttonText: '#fff',
  passed: '#2e6b3a',
  failed: '#a4262c',
};

// Android draws edge to edge, so the navigation bar covers the end of a long list.
export const scrollBottomPadding = Platform.select({ android: 72, default: 24 });
