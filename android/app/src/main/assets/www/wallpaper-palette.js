import {
  argbFromRgb, hexFromArgb, Hct, QuantizerCelebi, Score,
  SchemeTonalSpot, SchemeVibrant, SchemeNeutral, SchemeExpressive,
  SchemeMonochrome, SchemeFidelity, SchemeContent, SchemeRainbow, SchemeFruitSalad,
} from './material-color-utilities.js';

const sampleSize = 64;
const schemes = [
  ['tonal-spot', SchemeTonalSpot, '2025'],
  ['vibrant', SchemeVibrant, '2025'],
  ['neutral', SchemeNeutral, '2025'],
  ['expressive', SchemeExpressive, '2025'],
  ['monochrome', SchemeMonochrome, '2021'],
  ['fidelity', SchemeFidelity, '2021'],
  ['content', SchemeContent, '2021'],
  ['rainbow', SchemeRainbow, '2021'],
  ['fruit-salad', SchemeFruitSalad, '2021'],
];

export function wallpaperAccents(image) {
  const width = image.naturalWidth;
  const height = image.naturalHeight;
  if (!width || !height) return null;

  const scale = Math.min(1, sampleSize / Math.max(width, height));
  const canvas = document.createElement('canvas');
  canvas.width = Math.max(1, Math.round(width * scale));
  canvas.height = Math.max(1, Math.round(height * scale));
  const context = canvas.getContext('2d');
  if (!context) return null;
  context.drawImage(image, 0, 0, canvas.width, canvas.height);
  const { data } = context.getImageData(0, 0, canvas.width, canvas.height);

  const pixels = [];
  for (let i = 0; i < data.length; i += 4) {
    // Ignore clear pixels and faint edges created when Canvas resizes the image.
    if (data[i + 3] >= 128) pixels.push(argbFromRgb(data[i], data[i + 1], data[i + 2]));
  }
  if (!pixels.length) return null;

  const swatches = QuantizerCelebi.quantize(pixels, 5);
  const [seed] = Score.score(swatches, { desired: 1 });
  const source = Hct.fromInt(seed);
  return new Map(schemes.map(([name, Scheme, version]) => {
    const scheme = new Scheme(source, true, 0, version, 'phone');
    return [name, hexFromArgb(scheme.primary)];
  }));
}
