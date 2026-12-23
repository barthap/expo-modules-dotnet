import type { Screen } from '../checks/gallery';
import { buffersSection } from './buffers';
import { callbacksSection } from './callbacks';
import { errorsSection } from './errors';
import { eventsSection } from './events';
import { functionsSection } from './functions';
import { recordsSection } from './records';
import { sharedObjectsSection } from './sharedObjects';

export const coreScreen: Screen = {
  id: 'core',
  title: 'Core',
  sections: [
    functionsSection,
    recordsSection,
    callbacksSection,
    eventsSection,
    sharedObjectsSection,
    buffersSection,
    errorsSection,
  ],
};
