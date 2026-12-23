import { describe, expect, it } from 'vitest';

import { palettes, type Palette } from '../palettes';

// WCAG 2.1 relative luminance of a `#rrggbb` color.
function luminance(color: string): number {
  const [r, g, b] = [1, 3, 5].map((start) => {
    const channel = parseInt(color.slice(start, start + 2), 16) / 255;
    return channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

function contrast(first: string, second: string): number {
  const [light, dark] = [luminance(first), luminance(second)].sort((a, b) => b - a);
  return (light + 0.05) / (dark + 0.05);
}

const pairs: [keyof Palette, keyof Palette][] = [
  ['title', 'background'],
  ['subtitle', 'background'],
  ['label', 'background'],
  ['text', 'background'],
  ['passed', 'background'],
  ['failed', 'background'],
  ['buttonText', 'button'],
];

describe.each(Object.entries(palettes))('%s palette', (_name, colors) => {
  it('has a status bar style that shows on the background', () => {
    const light = luminance(colors.background) > 0.5;
    expect(colors.statusBarStyle).toBe(light ? 'dark-content' : 'light-content');
  });

  it.each(pairs)('%s is readable on %s', (text, surface) => {
    expect(contrast(colors[text], colors[surface])).toBeGreaterThanOrEqual(4.5);
  });
});
