import type { ComponentType } from 'react';

import type { Screen } from '../checks/gallery';

// Only Windows has native views.
export const nativeViewsModules: (Screen & { Interactive: ComponentType })[] = [];
