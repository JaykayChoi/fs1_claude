// Source of truth for the SHIPPED HUD icon set (sticker style).
// Renders all 11 glyphs onto a 256px grid (raster.html) for headless capture
// and per-cell cropping into FS1/Assets/Resources/Art/UI/Icons/.
// Current picks: unfold/mail/inven/extra-menu/harvest-all/ocean/port-list/
// homestead = original C glyphs; construct = crossed hammer+pickaxe;
// cur-pos = map pin; event = gift box.
import { writeFileSync } from 'fs';

const SW = { base: 5, thin: 3.5 };
const STYLE = { glyph: '#5b3a1e', accent: '#b6452c', under: '#fff3da' };

function attrStr(a) {
  return Object.entries(a).map(([k, v]) => `${k}="${v}"`).join(' ');
}

function shapeEl(s, attrs) {
  const el = `<${s.t} ${attrStr(s.a)} ${attrs}/>`;
  return s.tr ? `<g transform="${s.tr}">${el}</g>` : el;
}

// Per-icon normalization (applied around the viewBox center): s = uniform
// scale, dx/dy = shift AFTER scaling. Values are derived empirically by
// measuring the rendered alpha bounding box of each glyph (halo included,
// halo adds ~9.4 units total and does not scale), normalizing glyph height
// to ~48.6 units (≈58 with halo) and centering at (48,48). Wide glyphs
// (mail, homestead) are capped by width instead; simple glyphs (unfold) get
// a slightly smaller target because sparse shapes read visually larger.
const FIT = {
  // Round 2: fill the box — content (halo included) targets ~82-86 units of
  // the 96 box so buttons carry minimal dead padding. Perceived-size
  // compensation: sparse/narrow glyphs (chevrons, pin, helm) get a taller
  // target than wide ones (envelope, house) whose width already reads big.
  'unfold': { s: 1.9, dx: 14.7, dy: 0.3 },
  // Wide squat glyph (like mail): width-capped fill, recentered.
  'prologue-skip': { s: 1.36, dx: -4.7 },
  'event': { s: 1.66, dy: -4.7 },
  'mail': { s: 1.66, dy: -1.3 },
  'inven': { s: 1.71, dy: 0.3 },
  'extra-menu': { s: 1.26, dy: 0.3 },
  'harvest-all': { s: 1.56, dy: 0.6 },
  'construct': { s: 1.53, dx: 3.3, dy: 5.8 },
  'ocean': { s: 1.18, dy: -1.3 },
  // port-list reads bigger than its blocky silhouette suggests — kept a step
  // smaller than the grid (matches homestead's visual mass) so its halo
  // doesn't bleed to the button edge.
  'port-list': { s: 1.45, dy: 3.2 },
  'homestead': { s: 1.48, dy: -2.0 },
  'cur-pos': { s: 1.51, dy: -0.3 },
  // Two-figure glyph: tall-ish target (people read narrow). Refined from the
  // measured alpha bbox after the first render.
  'crew': { s: 1.52, dx: 0.95, dy: -3.8 },
  // Ship: width-and-height balanced; sails+hull silhouette reads big, so a
  // mid target keeps the halo off the button edge.
  'fleet': { s: 1.36, dx: 0, dy: 0.3 },
  // Balance scale: wide glyph (pans span 18..78) — width-capped fill like
  // mail/homestead; measured + refined from the rendered alpha bbox.
  'auction': { s: 1.24, dx: 0, dy: 1.0 },
};

// Shape props: fillC (fill), strokeC (stroke color override), inner (detail
// inside the silhouette: stroke defaults to none), accent (red outline),
// dot (solid red dot), sw, dash, tr.
// The cream sticker halo is a die-cut outline: the composed glyph's alpha is
// dilated (feMorphology) and re-thresholded, which hugs the true silhouette
// uniformly — per-shape fat strokes produced lumpy, notched halos on
// multi-shape glyphs (crossed tools, map pin, folded map).
function renderSticker(shapes, uid) {
  const top = shapes.map(s => {
    const sw = s.sw ?? SW.base;
    let stroke;
    if (s.dot) stroke = 'none';
    else if (s.inner) stroke = s.strokeC ?? 'none';
    else stroke = s.strokeC ?? (s.accent ? STYLE.accent : STYLE.glyph);
    const fill = s.dot ? STYLE.accent : (s.fillC ?? 'none');
    let attrs = `fill="${fill}" stroke="${stroke}" stroke-width="${sw}"`;
    if (s.dash) attrs += ` stroke-dasharray="${s.dash}"`;
    return shapeEl(s, attrs);
  }).join('\n    ');
  const fit = FIT[uid] ?? {};
  const s = fit.s ?? 1;
  const dx = fit.dx ?? 0;
  const dy = fit.dy ?? 0;
  const tr = `translate(${48 + dx} ${48 + dy}) scale(${s}) translate(-48 -48)`;
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96">
  <defs>
    <filter id="halo-${uid}" x="-30%" y="-30%" width="160%" height="160%">
      <feMorphology in="SourceAlpha" operator="dilate" radius="4.2" result="d"/>
      <feGaussianBlur in="d" stdDeviation="0.7" result="db"/>
      <feComponentTransfer in="db" result="dt"><feFuncA type="linear" slope="14" intercept="-6"/></feComponentTransfer>
      <feFlood flood-color="${STYLE.under}"/>
      <feComposite in2="dt" operator="in" result="h"/>
      <feMerge><feMergeNode in="h"/><feMergeNode in="SourceGraphic"/></feMerge>
    </filter>
  </defs>
  <g filter="url(#halo-${uid})">
    <g transform="${tr}" stroke-linecap="round" stroke-linejoin="round">
    ${top}
    </g>
  </g>
</svg>`;
}

// Gold rim nails for the HQ helm (between spokes, on the rim circle).
function rimNails() {
  const out = [];
  for (let i = 0; i < 4; i++) {
    const a = (22.5 + i * 90) * Math.PI / 180;
    out.push({ t: 'circle', a: { cx: +(48 + 19 * Math.cos(a)).toFixed(1), cy: +(48 + 19 * Math.sin(a)).toFixed(1), r: 1.6 }, fillC: '#e9c46a', inner: true });
  }
  return out;
}

function wheelSpokes() {
  const segs = [];
  for (let i = 0; i < 8; i++) {
    const a = (i * 45) * Math.PI / 180;
    segs.push(`M${(48 + 7.5 * Math.cos(a)).toFixed(2)} ${(48 + 7.5 * Math.sin(a)).toFixed(2)} L${(48 + 27.5 * Math.cos(a)).toFixed(2)} ${(48 + 27.5 * Math.sin(a)).toFixed(2)}`);
  }
  return segs.join(' ');
}

export const FINAL = {
  'unfold': [
    { t: 'path', a: { d: 'M57 31 L40 48 L57 65' } },
    { t: 'path', a: { d: 'M41 31 L24 48 L41 65' } },
  ],
  // Prologue cutscene skip button icon (next to the StrokeFillLabel "Skip"
  // text) — same shape as the retired baked art: skip-to-end media symbol,
  // two hollow play triangles + end bar.
  'prologue-skip': [
    { t: 'polygon', a: { points: '25,30 25,66 50,48' } },
    { t: 'polygon', a: { points: '47,30 47,66 72,48' } },
    { t: 'path', a: { d: 'M77 31 V65' }, sw: 5.5 },
  ],
  'event': [
    { t: 'path', a: { d: 'M48 38 C38 28 30 33 48 38 Z' }, fillC: '#e9c46a', sw: SW.thin },
    { t: 'path', a: { d: 'M48 38 C58 28 66 33 48 38 Z' }, fillC: '#e9c46a', sw: SW.thin },
    { t: 'rect', a: { x: 27, y: 38, width: 42, height: 11, rx: 3 }, fillC: '#c0392b' },
    { t: 'rect', a: { x: 31, y: 49, width: 34, height: 20, rx: 2 }, fillC: '#d9763a' },
    { t: 'rect', a: { x: 44, y: 38, width: 8, height: 31 }, fillC: '#e9c46a', sw: SW.thin },
  ],
  'mail': [
    { t: 'rect', a: { x: 26, y: 33, width: 44, height: 32, rx: 5 }, fillC: '#f6ecd2' },
    { t: 'path', a: { d: 'M29 38 L48 52 L67 38' } },
    { t: 'circle', a: { cx: 48, cy: 58, r: 5 }, accent: true, fillC: '#b6452c' },
  ],
  'inven': [
    { t: 'path', a: { d: 'M28 42 a20 13 0 0 1 40 0 Z' }, fillC: '#c08344' },
    { t: 'rect', a: { x: 28, y: 42, width: 40, height: 25, rx: 3 }, fillC: '#a9692f' },
    { t: 'rect', a: { x: 44, y: 47.5, width: 8, height: 9, rx: 2 }, accent: true, fillC: '#e9c46a' },
  ],
  'extra-menu': [
    { t: 'path', a: { d: wheelSpokes() }, sw: 5.5 },
    { t: 'path', a: { d: wheelSpokes() }, strokeC: '#c08344', sw: 2.6, inner: true },
    { t: 'circle', a: { cx: 48, cy: 48, r: 19 }, sw: 6 },
    { t: 'circle', a: { cx: 48, cy: 48, r: 19 }, strokeC: '#c08344', sw: 3, inner: true },
    ...rimNails(),
    { t: 'circle', a: { cx: 48, cy: 48, r: 7 }, fillC: '#c08344' },
    { t: 'circle', a: { cx: 48, cy: 48, r: 2.8 }, fillC: '#e9c46a', inner: true },
  ],
  'harvest-all': [
    { t: 'circle', a: { cx: 37, cy: 38.5, r: 6 }, fillC: '#d9763a' },
    { t: 'circle', a: { cx: 35, cy: 36.5, r: 1.8 }, fillC: '#f0a366', inner: true },
    { t: 'circle', a: { cx: 48, cy: 35.5, r: 7 }, fillC: '#c0392b' },
    { t: 'circle', a: { cx: 45.5, cy: 33, r: 2 }, fillC: '#d95c4a', inner: true },
    { t: 'path', a: { d: 'M48 28.5 V25.5' }, sw: 2.6 },
    { t: 'circle', a: { cx: 59, cy: 38.5, r: 6 }, fillC: '#e3a73c' },
    { t: 'circle', a: { cx: 57, cy: 36.5, r: 1.8 }, fillC: '#f2c46d', inner: true },
    { t: 'path', a: { d: 'M26 45 L70 45 L63 69 L33 69 Z' }, fillC: '#c98f4e' },
    { t: 'path', a: { d: 'M29.5 53 H66.5' }, strokeC: '#8a5226', sw: 2.5, inner: true },
    { t: 'path', a: { d: 'M31.5 61 H64.5' }, strokeC: '#8a5226', sw: 2.5, inner: true },
    { t: 'path', a: { d: 'M39 47.5 V67' }, strokeC: '#8a5226', sw: 2.5, inner: true },
    { t: 'path', a: { d: 'M48 47.5 V67' }, strokeC: '#8a5226', sw: 2.5, inner: true },
    { t: 'path', a: { d: 'M57 47.5 V67' }, strokeC: '#8a5226', sw: 2.5, inner: true },
    { t: 'rect', a: { x: 26.5, y: 43.5, width: 43, height: 4.5, rx: 2 }, fillC: '#d9a05e', sw: SW.thin },
  ],
  'construct': [
    { t: 'path', a: { d: 'M30 36 C40 27 56 27 66 36 C56 32.5 40 32.5 30 36 Z' }, tr: 'rotate(42 48 48)', fillC: '#9aa3ad', sw: SW.thin },
    { t: 'rect', a: { x: 44.5, y: 34, width: 7, height: 38, rx: 3.5 }, tr: 'rotate(42 48 48)', fillC: '#c08344', sw: SW.thin },
    { t: 'rect', a: { x: 33, y: 25, width: 30, height: 13, rx: 3 }, tr: 'rotate(-42 48 48)', fillC: '#9aa3ad', sw: SW.thin },
    { t: 'rect', a: { x: 44.5, y: 38, width: 7, height: 34, rx: 3.5 }, tr: 'rotate(-42 48 48)', fillC: '#c08344', sw: SW.thin },
  ],
  'ocean': [
    { t: 'circle', a: { cx: 48, cy: 25, r: 5.5 } },
    { t: 'path', a: { d: 'M48 30.5 V79' } },
    { t: 'path', a: { d: 'M36 41 H60' } },
    { t: 'path', a: { d: 'M27 52 H21 a27 27 0 0 0 54 0 h-6' } },
  ],
  // The folded treasure-map glyph (originally drafted for event) — event
  // itself ships the gift box, so the map is free for the port list.
  'port-list': [
    { t: 'path', a: { d: 'M27 31 L41 26 L55 31 L69 26 L69 61 L55 66 L41 61 L27 66 Z' }, fillC: '#f2e3bb' },
    { t: 'path', a: { d: 'M41 26 V61' }, sw: SW.thin },
    { t: 'path', a: { d: 'M55 31 V66' }, sw: SW.thin },
    { t: 'path', a: { d: 'M33 56 C40 47 47 55 53 46' }, sw: SW.thin, dash: '4 5', accent: true },
    { t: 'path', a: { d: 'M55 36 L62 43 M62 36 L55 43' }, sw: SW.thin, accent: true },
  ],
  'homestead': [
    { t: 'rect', a: { x: 58, y: 31, width: 7, height: 10 }, fillC: '#8a5a33' },
    { t: 'path', a: { d: 'M28 50 V69 H68 V50' }, fillC: '#f3e2ba' },
    { t: 'path', a: { d: 'M23 52 L48 30 L73 52 Z' }, accent: true, fillC: '#b6452c' },
    { t: 'path', a: { d: 'M43 69 V61 a5 5 0 0 1 10 0 V69' }, fillC: '#9c6b3a' },
  ],
  'cur-pos': [
    { t: 'path', a: { d: 'M48 26 C58 26 65 33 65 43 C65 54 48 71 48 71 C48 71 31 54 31 43 C31 33 38 26 48 26 Z' }, accent: true, fillC: '#b6452c' },
    { t: 'circle', a: { cx: 48, cy: 42, r: 7 }, fillC: '#f6ecd2', sw: SW.thin },
  ],
  // 동료 (crew): two companion figures, head + bust. Two-tone so they read as
  // distinct people — back figure (right) in wood, front figure (left) in
  // cream, drawn last so it overlaps. Bust = flat-bottomed semicircle whose
  // arc peak meets the head, giving a neckless silhouette that stays legible
  // at 40px (separate neck/limbs vanish at that size).
  'crew': [
    { t: 'circle', a: { cx: 59, cy: 39, r: 8.5 }, fillC: '#c98f4e' },
    { t: 'path', a: { d: 'M47 71 V60 a12 12 0 0 1 24 0 V71 Z' }, fillC: '#c98f4e' },
    { t: 'circle', a: { cx: 37, cy: 39, r: 9 }, fillC: '#f6ecd2' },
    { t: 'path', a: { d: 'M24 71 V59 a13 13 0 0 1 26 0 V71 Z' }, fillC: '#f6ecd2' },
  ],
  // 함대 (fleet): a single sailing ship reads as the fleet. Mast drawn first
  // (its mid-section is hidden by the sails; only the masthead spar and the
  // segment into the deck show); two billowing sails (main right, jib left)
  // in two cream tones; wood hull over the mast foot; a red pennant at the
  // masthead for the accent pop the other warm icons carry.
  'fleet': [
    { t: 'path', a: { d: 'M48 23 V61' }, sw: 5 },
    { t: 'path', a: { d: 'M48 27 L48 57 L64 57 C58 43 53 34 48 27 Z' }, fillC: '#f6ecd2' },
    { t: 'path', a: { d: 'M48 31 L48 56 L35 56 C40 45 44 38 48 31 Z' }, fillC: '#f2e3bb' },
    { t: 'path', a: { d: 'M24 61 H72 L66 71 Q48 75 30 71 Z' }, fillC: '#c98f4e' },
    { t: 'path', a: { d: 'M48 23 L58 26.5 L48 30 Z' }, accent: true, fillC: '#b6452c' },
  ],
  // 거래소 (auction): a balance scale — post + beam + two hanging pans, the
  // marketplace/trade motif. Wood post/base, steel beam, two-tone cream pans
  // (front-left cream vs back-right darker, the crew two-tone rule), a gold
  // coin resting on the left pan, and the one red pop as the top finial knob.
  'auction': [
    { t: 'path', a: { d: 'M38 70 H58 L54 63 H42 Z' }, fillC: '#c98f4e' },
    { t: 'rect', a: { x: 45.5, y: 34, width: 5, height: 30, rx: 2 }, fillC: '#a9692f' },
    { t: 'path', a: { d: 'M26 34 H70' }, sw: 5 },
    { t: 'path', a: { d: 'M26 34 L20 48 M26 34 L32 48' }, sw: SW.thin },
    { t: 'path', a: { d: 'M70 34 L64 48 M70 34 L76 48' }, sw: SW.thin },
    { t: 'circle', a: { cx: 26, cy: 44.5, r: 3.5 }, fillC: '#e9c46a', sw: SW.thin },
    { t: 'path', a: { d: 'M18 48 A8 8 0 0 0 34 48 Z' }, fillC: '#f6ecd2' },
    { t: 'path', a: { d: 'M62 48 A8 8 0 0 0 78 48 Z' }, fillC: '#f2e3bb' },
    { t: 'circle', a: { cx: 48, cy: 29, r: 4.5 }, accent: true, fillC: '#b6452c' },
  ],
};

// ── raster.html: 256px grid + manifest for cropping ────────────
const COLS = 6;
let cells = '';
const manifest = [];
Object.entries(FINAL).forEach(([icon, shapes], idx) => {
  const x = (idx % COLS) * 256;
  const y = Math.floor(idx / COLS) * 256;
  cells += `<div style="position:absolute;left:${x}px;top:${y}px;width:256px;height:256px">${renderSticker(shapes, icon)}</div>\n`;
  manifest.push([icon, x, y]);
});
writeFileSync('raster.html', `<!DOCTYPE html><html><head><meta charset="utf-8">
<style>body{margin:0}div svg{width:100%;height:100%}</style></head><body>${cells}</body></html>`);
writeFileSync('_raster_manifest.json', JSON.stringify(manifest));
console.log('raster.html:', manifest.length, 'icons');
