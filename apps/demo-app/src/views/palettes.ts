// No `react-native` import here: the unit tests load this file.

export type Palette = {
  statusBarStyle: 'dark-content' | 'light-content';
  background: string;
  border: string;
  title: string;
  subtitle: string;
  label: string;
  text: string;
  button: string;
  buttonPressed: string;
  buttonText: string;
  passed: string;
  failed: string;
};

export const palettes: { light: Palette; dark: Palette } = {
  light: {
    statusBarStyle: 'dark-content',
    background: '#f4f6f1',
    border: '#cfd8dc',
    title: '#24515c',
    subtitle: '#5b6170',
    label: '#716033',
    text: '#111827',
    button: '#24515c',
    buttonPressed: '#183a42',
    buttonText: '#ffffff',
    passed: '#2e6b3a',
    failed: '#a4262c',
  },
  dark: {
    statusBarStyle: 'light-content',
    background: '#121719',
    border: '#37474f',
    title: '#9ad3df',
    subtitle: '#a8b0bf',
    label: '#d3c28d',
    text: '#eceff1',
    button: '#2f6b79',
    buttonPressed: '#24515c',
    buttonText: '#ffffff',
    passed: '#81cf90',
    failed: '#ff9b9b',
  },
};
