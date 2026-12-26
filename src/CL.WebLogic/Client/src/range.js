/**
 * Sliders with [data-wl-value-variable="--name"] (on the input or an element around it): keeps the CSS custom property
 * at the slider's position, from 0 to 1, for frameworks that draw the filled part of the track from it.
 */
const SELECTOR = '[data-wl-value-variable]';

/** The position of a slider from 0 to 1. */
export function position(value, min, max) {
  const from = min === '' || min === undefined || Number.isNaN(Number(min)) ? 0 : Number(min);
  const to = max === '' || max === undefined || Number.isNaN(Number(max)) ? 100 : Number(max);
  return to <= from ? 0 : Math.min(1, Math.max(0, (Number(value) - from) / (to - from)));
}

/** Updates the property of a slider. */
export function syncRange(input) {
  const holder = input.closest(SELECTOR);
  const name = holder?.getAttribute('data-wl-value-variable');
  if (name && /^--[a-z0-9-]+$/.test(name)) holder.style.setProperty(name, String(position(input.value, input.min, input.max)));
}

let listening = false;

/** Sets the property of every slider in root and keeps it in step. */
export function bindRanges(root) {
  if (!listening) {
    listening = true;
    document.addEventListener('input', (event) => {
      if (event.target instanceof HTMLInputElement && event.target.type === 'range') syncRange(event.target);
    });
    document.addEventListener('reset', (event) => {
      // The values change after the event.
      setTimeout(() => event.target.querySelectorAll('input[type="range"]').forEach(syncRange));
    });
  }
  if (root instanceof HTMLInputElement && root.type === 'range') syncRange(root);
  for (const input of root.querySelectorAll('input[type="range"]')) syncRange(input);
}
