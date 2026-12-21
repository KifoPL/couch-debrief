/* John on the couch, alive: the idle-sit clip of the animation rig (issue #12, docs/design-mockups/animate-john-prototype/anim),
   with eyes that follow the visitor's mouse. Swaps itself over the static couch-smug.svg, which stays as the no-JS and
   reduced-motion picture. Keys are [timeMs, value, ease]; the ease shapes the segment ending at that key. */
(() => {
  'use strict';
  const box = document.querySelector('.john');
  if (!box || !window.matchMedia) return;

  // ---------- easing, shapes, clip ----------
  const back = s => t => 1 + (s + 1) * Math.pow(t - 1, 3) + s * Math.pow(t - 1, 2);
  const EASE = {
    in: t => t * t, out: t => 1 - (1 - t) * (1 - t), io: t => t < .5 ? 2 * t * t : 1 - Math.pow(-2 * t + 2, 2) / 2,
    out3: t => 1 - Math.pow(1 - t, 3), sine: t => .5 - .5 * Math.cos(Math.PI * t), back: back(1.70158),
  };
  const nums = d => d.match(/-?\d+(\.\d+)?/g).map(Number);
  const LIDS = {   // per eye (yl, yr, sag), upper then lower lid: [L upper, L lower, R upper, R lower]
    smug:  [-13, -7, 0, 60, 60, 0, 3, -5, 0, 60, 60, 0],
    alert: [-40, -40, -2, 60, 60, 0, -40, -40, -2, 60, 60, 0],
    sly:   [-12, -5, 0, 50, 50, -3, -5, -12, 0, 50, 50, -3],
  };
  const BROWS = { smug: [0, 0, 0, 0, -9, -5], up: [0, -11, 3, 0, -12, -3], oneUp: [0, 3, 2, 0, -15, -8] };   // (dx, dy, deg) L, R
  const MOUTH = {   // 26 path numbers, then the dimple opacity
    smug: nums('M-42,0 C-26,8 -4,12 8,10 C22,8 36,-4 46,-20 C40,2 26,19 6,20 C-12,21 -32,13 -42,0 Z').concat(1),
    o: nums('M-7,2 C-7,-2.4 -2.1,-6 4,-6 C10.1,-6 15,-2.4 15,2 C15,6.4 10.1,10 4,10 C-2.1,10 -7,6.4 -7,2 Z').concat(0),
  };
  // Tone moods held over the idle clip (the landing page's Gentle / Honest / Savage switch). Honest is the idle clip itself.
  const MOODS = {
    // number sets from docs/design-mockups/site-redesign-prototype/art/README.md (match couch-gentle.svg / couch-savage.svg)
    gentle: { lids: [-38, -38, -5, 40, 40, -12, -38, -38, -5, 40, 40, -12], brows: [0, -5, 4, 0, -5, -4],
      mouth: nums('M-34,-2 C-22,5 -10,8 0,8 C10,8 22,5 34,-2 C26,10 12,15 0,15 C-12,15 -26,10 -34,-2 Z').concat(0) },
    savage: { lids: [-24, 0, 0, 46, 46, -4, 0, -24, 0, 46, 46, -4], brows: [0, 6, 11, 0, -15, -9],
      mouth: nums('M-44,5 C-28,11 -6,13 8,10 C24,6 40,-8 51,-26 C45,0 29,20 6,22 C-14,23 -34,17 -44,5 Z').concat(1) },
  };
  const DEF = {
    'body.x': 0, 'body.rot': 0, 'body.sq': 0, look: [10, 9], lids: LIDS.smug, blink: 0, brows: BROWS.smug,
    mouth: MOUTH.smug, 'mouth.pos': [0, 0], 'mouth.s': [1, 1], cable: [0, 0],
  };

  const by = dy => [0, dy, 0, 0, dy, 0];
  const zeros = v => Array.isArray(v) ? v.map(() => 0) : 0;
  function cyc(D, T, lag, hi, up = .45) {
    const keys = [];
    for (let i = -1; i * T < D + T; i++) keys.push([i * T + lag, zeros(hi), 'sine'], [i * T + lag + up * T, hi, 'sine']);
    return keys;
  }
  function breath(D, n, a) {
    const T = D / n;
    return { 'body.sq+breath': cyc(D, T, 0, a), 'brows+breath': cyc(D, T, 140, by(-110 * a)),
      'mouth.pos+breath': cyc(D, T, 260, [0, -120 * a]), 'cable+breath': cyc(D, T, 420, [150 * a, -180 * a]) };
  }
  function blinks(list) {
    const b = [[0, 0]], br = [[0, by(0)]], lk = [[0, [0, 0]]];
    const one = t => {
      b.push([t, 0], [t + 75, 1, 'in'], [t + 110, 1], [t + 260, 0, 'out3']);
      br.push([t + 30, by(0)], [t + 110, by(2.5), 'out'], [t + 300, by(0), 'io']);
      lk.push([t + 20, [0, 0]], [t + 100, [0, 2.5], 'out'], [t + 280, [0, 0], 'io']);
    };
    for (const e of list) { const t = Array.isArray(e) ? e[0] : e; one(t); if (Array.isArray(e)) one(t + 300); }
    return { blink: b, 'brows+blink': br, 'look+blink': lk };
  }
  function looks(start, list) {
    const keys = [[0, start]]; let p = start;
    for (const [t, x, y] of list) {
      keys.push([t, p], [t + 70, [x + .14 * (x - p[0]), y + .14 * (y - p[1])], 'out3'], [t + 160, [x, y], 'io']);
      p = [x, y];
    }
    return keys;
  }
  const D = 8000;
  const TRACKS = {
    ...breath(D, 2, .022),
    ...blinks([3010, [4420, 'double'], 6180, 7560]),
    look: looks([10, 9], [[800, -12, 5], [1700, -9, -11], [3000, 16, -1], [3900, 13, 11], [4900, 0, 6], [6050, -15, 8], [6950, 10, 9]]),
    brows: [[0, BROWS.smug], [1580, BROWS.smug], [1760, BROWS.up, 'back'], [2850, BROWS.up], [3080, BROWS.smug, 'back'], [4800, BROWS.smug], [4990, BROWS.oneUp, 'back'], [5850, BROWS.oneUp], [6100, BROWS.smug]],
    lids: [[0, LIDS.smug], [1650, LIDS.smug], [1830, LIDS.alert, 'back'], [2920, LIDS.alert], [3140, LIDS.smug], [4860, LIDS.smug], [5060, LIDS.sly], [5950, LIDS.sly], [6160, LIDS.smug]],
    mouth: [[0, MOUTH.smug], [1720, MOUTH.smug], [1930, MOUTH.o], [2980, MOUTH.o], [3230, MOUTH.smug, 'back']],
    'mouth.s': [[0, [1, 1]], [4950, [1, 1]], [5200, [1.14, 1.1], 'back'], [5950, [1.14, 1.1]], [6300, [1, 1]]],
    'body.rot': [[0, 0], [950, 0], [1500, -1.2], [1850, -1.2], [2450, -2.4], [3150, -2.4], [3850, 1.6], [5050, 1.6], [5700, .4], [6200, .4], [7000, 0]],
    'body.x': [[0, 0], [950, 0], [1500, -2], [3150, -4], [3850, 3], [5050, 3], [5700, 0]],
    'body.sq': [[0, 0], [1780, 0], [1980, .018, 'out'], [2900, .018], [3200, 0], [7150, 0], [7350, -.014], [7800, 0]],
    'cable+wind': cyc(D, 2000, 300, [5, 2], .5),
  };
  const CH = {};
  for (const [name, keys] of Object.entries(TRACKS)) {
    const [base, label] = name.split('+'), ks = keys.map(([t, v, e]) => [t, v, e || 'io']).sort((a, b) => a[0] - b[0]);
    CH[base] ||= { base: null, adds: [] };
    if (label) CH[base].adds.push(ks); else CH[base].base = ks;
  }

  // ---------- evaluator ----------
  function sample(keys, t) {
    if (t <= keys[0][0]) return keys[0][1];
    if (t >= keys[keys.length - 1][0]) return keys[keys.length - 1][1];
    let i = 1; while (keys[i][0] < t) i++;
    const a = keys[i - 1], b = keys[i], u = EASE[b[2]]((t - a[0]) / (b[0] - a[0]));
    return typeof a[1] === 'number' ? a[1] + (b[1] - a[1]) * u : a[1].map((x, j) => x + (b[1][j] - x) * u);
  }
  const M = { to: null, from: null, at: -1e9, shown: null };
  const TALK = { from: 0, until: -1 };   // virtual-time window in which John is saying his bubble   // held mood: target name, values when it changed, when
  function pose(t) {
    const raw = t;
    t = ((t % D) + D) % D;
    const v = {};
    for (const name in DEF) {
      const c = CH[name];
      let x = c && c.base ? sample(c.base, t) : DEF[name];
      if (c) for (const add of c.adds) { const y = sample(add, t); x = typeof x === 'number' ? x + y : x.map((p, j) => p + y[j]); }
      v[name] = x;
    }
    // blend toward the held mood (or back to the idle clip) over 420 ms
    const u = EASE.out3(Math.min(1, Math.max(0, (raw - M.at) / 420))), tgt = M.to && MOODS[M.to];
    for (const k of ['lids', 'brows', 'mouth']) {
      const from = M.from ? M.from[k] : v[k], to = tgt ? tgt[k] : v[k];
      v[k] = from.map((x, j) => x + (to[j] - x) * u);
    }
    if (u >= 1 && !tgt) M.from = null;
    M.shown = { lids: v.lids, brows: v.brows, mouth: v.mouth };
    // talking: while his bubble fills, the mouth flaps toward the open "o" in uneven syllables
    if (raw > TALK.from && raw < TALK.until) {
      const k = raw - TALK.from, env = Math.min(1, k / 120, (TALK.until - raw) / 160);
      const syl = Math.abs(Math.sin(k / 82)) * (0.55 + 0.45 * Math.sin(k / 247 + 1)) * env;
      v.mouth = v.mouth.map((x, j) => x + (MOUTH.o[j] - x) * syl * 0.85);
      v['mouth.s'] = [v['mouth.s'][0], v['mouth.s'][1] * (1 + 0.12 * syl)];
    }
    return v;
  }

  // ---------- springs (120 Hz fixed step) and cursor follow ----------
  const DT = 1000 / 120, PLACE = { x: 226, y: 262, rot: -7, s: .66 }, EYE = { L: [186, 206], R: [326, 206] };
  const SPRINGS = { tip: [2.1, .3], face: [3.6, .5], mouth: [2.6, .42], eyeL: [5.2, .62], eyeR: [5.2, .62] };
  let cursor = null, lastMove = -1e9, W = 0;   // stage coords of the mouse; W = how much the eyes follow it (lookW)
  function bodyXf(v) {
    const r = v['body.rot'] * Math.PI / 180, c = Math.cos(r), s = Math.sin(r), sx = 1 - .55 * v['body.sq'], sy = 1 + v['body.sq'];
    return { c, s, sx, sy, at: (x, y) => { const lx = (x - 256) * sx, ly = (y - 424) * sy; return [256 + v['body.x'] + lx * c - ly * s, 424 + lx * s + ly * c]; } };
  }
  function lookTarget(v, eye) {
    const k = v.look;
    if (W <= 0 || !cursor) return k;
    const r = PLACE.rot * Math.PI / 180, x = (eye[0] - 256) * PLACE.s, y = (eye[1] - 262) * PLACE.s;
    let dx = cursor[0] - (PLACE.x + x * Math.cos(r) - y * Math.sin(r)), dy = cursor[1] - (PLACE.y + x * Math.sin(r) + y * Math.cos(r));
    const d = Math.hypot(dx, dy) || 1, m = 23 * (1 - Math.exp(-d / 70)) / d, c = Math.cos(-r), s = Math.sin(-r);
    dx *= m; dy *= m;
    return [k[0] + (dx * c - dy * s - k[0]) * W, k[1] + (dx * s + dy * c - k[1]) * W];
  }
  function targets(t) {
    const v = pose(t), b = bodyXf(v), f = b.at(256, 230);
    return { tip: b.at(352, 60), face: f, mouth: f, eyeL: lookTarget(v, EYE.L), eyeR: lookTarget(v, EYE.R) };
  }
  const S = { t: 0, st: {} };
  { const T = targets(0); for (const k in SPRINGS) S.st[k] = { p: T[k].slice(), v: [0, 0] }; }
  function step() {
    S.t += DT;
    const T = targets(S.t), h = DT / 1000;
    for (const k in SPRINGS) {
      const [hz, zeta] = SPRINGS[k], w = 2 * Math.PI * hz, st = S.st[k];
      for (let i = 0; i < 2; i++) { st.v[i] += (w * w * (T[k][i] - st.p[i]) - 2 * zeta * w * st.v[i]) * h; st.p[i] += st.v[i] * h; }
    }
  }
  const clampLen = (x, y, max) => { const d = Math.hypot(x, y); return d > max ? [x * max / d, y * max / d] : [x, y]; };

  // ---------- the rig: the couch-smug.svg scene, John's parts as separate nodes ----------
  const SHELL = '#FF5B3A', SHADE = '#D43D22', INK = '#1D1B38', PAPER = '#FFF9F2';
  const BROW = 'M-46,-13 C-46,-21 -40,-26 -32,-26 L32,-26 C40,-26 46,-21 46,-13 L46,20 L-46,20 Z';
  const stick = s => `<g id="j-stick-${s}"><circle r="54" fill="${PAPER}"/>`
    + `<g id="j-cap-${s}"><circle r="27" fill="${INK}"/><circle r="16" fill="#3B3866"/><circle cx="-9" cy="-9" r="5.5" fill="${PAPER}"/></g>`
    + `<path id="j-lid-${s}" fill="${SHELL}"/><path id="j-lowlid-${s}" fill="${SHELL}"/>`
    + `<path id="j-lidline-${s}" fill="none" stroke="${INK}" stroke-width="7" stroke-linecap="round"/>`
    + `<circle r="57" fill="none" stroke="${SHADE}" stroke-width="9"/></g>`;
  box.insertAdjacentHTML('beforeend', `<svg viewBox="0 108 512 384" aria-hidden="true" focusable="false">
<g transform="translate(256,478)"><rect x="-196" y="-12" width="30" height="14" rx="4" fill="#175A63"/><rect x="166" y="-12" width="30" height="14" rx="4" fill="#175A63"/><rect x="-200" y="-236" width="400" height="200" rx="44" fill="#1F7781"/><rect x="-212" y="-100" width="424" height="90" rx="22" fill="#2E9CA3"/><rect x="-240" y="-150" width="76" height="140" rx="34" fill="#2E9CA3"/><rect x="164" y="-150" width="76" height="140" rx="34" fill="#2E9CA3"/></g>
<rect x="-46" y="-46" width="92" height="92" rx="22" transform="translate(378,330) rotate(14)" fill="#FFC531"/>
<ellipse cx="226" cy="382" rx="128" ry="10" fill="#1F7781"/>
<g transform="translate(226,262) rotate(-7) scale(0.66) translate(-256,-262)"><g id="j-pivot">
<path id="j-cable" fill="none" stroke="${SHADE}" stroke-width="9" stroke-linecap="round" stroke-linejoin="round"/>
<path id="j-brow-left" fill="${SHADE}" d="${BROW}"/><path id="j-brow-right" fill="${SHADE}" d="${BROW}"/>
<path fill="${SHELL}" d="M256,122 L350,122 C424,122 462,152 470,214 C477,270 494,330 482,382 C473,420 428,430 402,404 C380,382 372,350 322,350 L190,350 C140,350 132,382 110,404 C84,430 39,420 30,382 C18,330 35,270 42,214 C50,152 88,122 162,122 Z"/>
<path fill="${SHADE}" stroke="${SHADE}" stroke-width="6" stroke-linejoin="round" d="M70,274 h14 v-14 h16 v14 h14 v16 h-14 v14 h-16 v-14 h-14 Z"/>
<circle cx="410" cy="298" r="13" fill="#FFC531"/><circle cx="438" cy="270" r="13" fill="#FFC531"/>
${stick('left')}${stick('right')}
<g id="j-mouth"><path id="j-mouth-shadow" transform="translate(0,9)" fill="${SHADE}" stroke="${SHADE}" stroke-width="8" stroke-linejoin="round"/>
<path id="j-mouth-dimple" d="M41,-33 C51,-32 58,-25 59,-14" fill="none" stroke="${INK}" stroke-width="7" stroke-linecap="round"/>
<path id="j-mouth-shape" fill="${INK}" stroke="${INK}" stroke-width="8" stroke-linejoin="round"/></g>
</g></g></svg>`);
  const $ = id => document.getElementById('j-' + id), f = n => Math.round(n * 100) / 100;
  const set = (id, a, val) => $(id).setAttribute(a, val);

  function lidEdge(yl, yr, sag) {
    const R = 54; yl = Math.max(-R, Math.min(R, yl)); yr = Math.max(-R, Math.min(R, yr));
    const xl = -Math.sqrt(R * R - yl * yl), xr = Math.sqrt(R * R - yr * yr);
    return { yl, yr, xr, curve: `C${f(.4 * xr)},${f(yr + sag)} ${f(.4 * xl)},${f(yl + sag)} ${f(xl)},${f(yl)}` };
  }
  const CABLE = [[256, 126, 0], [256, 96, .08], [262, 78, .22], [286, 70, .42], [314, 61, .68], [330, 74, .84], [352, 60, 1]];
  function apply(v) {
    const b = bodyXf(v), st = S.st;
    set('pivot', 'transform', `translate(${f(256 + v['body.x'])},424) rotate(${f(v['body.rot'])}) scale(${f(b.sx * 1000) / 1000},${f(b.sy * 1000) / 1000}) translate(-256,-424)`);
    const local = (k, anchor, gain, max) => {
      const T = b.at(anchor[0], anchor[1]), dx = (st[k].p[0] - T[0]) * gain, dy = (st[k].p[1] - T[1]) * gain;
      return clampLen((dx * b.c + dy * b.s) / b.sx, (-dx * b.s + dy * b.c) / b.sy, max);
    };
    const tip = local('tip', [352, 60], 1, 46), fd = local('face', [256, 230], .55, 9), md = local('mouth', [256, 230], .6, 12);
    const co = [tip[0] + v.cable[0], tip[1] + v.cable[1]], P = CABLE.map(([x, y, w]) => `${f(x + co[0] * w)},${f(y + co[1] * w)}`);
    set('cable', 'd', `M${P[0]} C${P[1]} ${P[2]} ${P[3]} C${P[4]} ${P[5]} ${P[6]}`);

    // gaze: the keyed look, blended toward the spring-smoothed cursor look by W
    const k = v.look, mixLook = p => [k[0] + (p[0] - k[0]) * W, k[1] + (p[1] - k[1]) * W];
    const cl = clampLen(...mixLook(st.eyeL.p), 23), cr = clampLen(...mixLook(st.eyeR.p), 23);
    const avg = [(cl[0] + cr[0]) / 2, (cl[1] + cr[1]) / 2];
    const face = [fd[0] + .2 * (avg[0] - 10), fd[1] + .14 * (avg[1] - 9)], mface = [md[0] + .26 * (avg[0] - 10), md[1] + .14 * (avg[1] - 9)];

    const blink = v.blink, L = v.lids, mix = (a, m) => a + (m - a) * blink;
    const eye = (side, cx, cap, o) => {
      set('stick-' + side, 'transform', `translate(${f(cx + face[0])},${f(206 + face[1])}) scale(${f(1 + .05 * blink)},${f(1 - .09 * blink)})`);
      set('cap-' + side, 'transform', `translate(${f(cap[0])},${f(cap[1])})`);
      const g = .35 * (cap[1] - 8);   // the upper lid rides the gaze
      const u = [mix(L[o] + g, 10), mix(L[o + 1] + g, 10), mix(L[o + 2], 10)], lo = [mix(L[o + 3], 10), mix(L[o + 4], 10), mix(L[o + 5], 10)];
      lo[0] = Math.max(lo[0], u[0]); lo[1] = Math.max(lo[1], u[1]);
      const U = lidEdge(...u), Wd = lidEdge(...lo);
      set('lid-' + side, 'd', `M-60,-60 L60,-60 L60,${f(U.yr)} L${f(U.xr)},${f(U.yr)} ${U.curve} L-60,${f(U.yl)} Z`);
      set('lowlid-' + side, 'd', `M-60,60 L60,60 L60,${f(Wd.yr)} L${f(Wd.xr)},${f(Wd.yr)} ${Wd.curve} L-60,${f(Wd.yl)} Z`);
      set('lidline-' + side, 'd', `M${f(U.xr)},${f(U.yr)} ${U.curve}`);
    };
    eye('left', 186, cl, 0); eye('right', 326, cr, 6);

    const B = v.brows;
    set('brow-left', 'transform', `translate(${f(186 + B[0] + face[0] * .5)},${f(117 + B[1] + face[1] * .5)}) rotate(${f(B[2])})`);
    set('brow-right', 'transform', `translate(${f(326 + B[3] + face[0] * .5)},${f(117 + B[4] + face[1] * .5)}) rotate(${f(B[5])})`);

    const m = v.mouth, mp = v['mouth.pos'], ms = v['mouth.s'];
    let d = `M${f(m[0])},${f(m[1])}`;
    for (let i = 0; i < 4; i++) { const j = 2 + i * 6; d += ` C${f(m[j])},${f(m[j + 1])} ${f(m[j + 2])},${f(m[j + 3])} ${f(m[j + 4])},${f(m[j + 5])}`; }
    set('mouth', 'transform', `translate(${f(256 + mface[0] + mp[0])},${f(300 + mface[1] + mp[1])}) scale(${f(ms[0])},${f(ms[1])})`);
    set('mouth-shape', 'd', d + ' Z'); set('mouth-shadow', 'd', d + ' Z'); set('mouth-dimple', 'stroke-opacity', f(m[26]));
  }
  apply(pose(0));
  box.classList.add('live');   // CSS now shows the rig instead of the picture (unless reduced motion)

  // ---------- loop: only while motion is allowed, the tab is visible and John is on screen ----------
  const still = matchMedia('(prefers-reduced-motion: reduce)');
  let onScreen = true, running = false, raf = 0, vt = 0, last = 0;
  function tick(now) {
    vt += Math.min(100, now - last); last = now;
    const since = now - lastMove, w = since < 1000 ? 1 : Math.max(0, 1 - (since - 1000) / 550);
    W = w * w * (3 - 2 * w);
    while (S.t + DT <= vt) step();
    apply(pose(vt));
    raf = requestAnimationFrame(tick);
  }
  function update() {
    const go = !still.matches && !document.hidden && onScreen;
    if (go && !running) { last = performance.now(); raf = requestAnimationFrame(tick); }
    if (!go) cancelAnimationFrame(raf);
    running = go;
  }
  still.addEventListener('change', update);
  document.addEventListener('visibilitychange', update);
  if ('IntersectionObserver' in window) new IntersectionObserver(es => { onScreen = es[es.length - 1].isIntersecting; update(); }).observe(box);
  update();

  // the page's tone switch: hold a mood's face over the idle clip; the static picture swaps for no-motion visitors
  const pic = box.querySelector('img');
  window.johnMood = name => {
    const to = MOODS[name] ? name : null;
    if (pic) pic.src = `assets/art/couch-${to || 'smug'}.svg`;
    M.from = M.shown; M.to = to; M.at = vt;
    if (!running) apply(pose(vt + 1000));
  };
  // the page's bubble: talk for ms milliseconds (nothing moves for no-motion visitors)
  window.johnTalk = ms => { TALK.from = vt; TALK.until = vt + ms; };

  // eyes follow a real mouse only (touch and pen keep the idle loop)
  addEventListener('pointermove', e => {
    if (e.pointerType !== 'mouse' || !running) return;
    const r = box.getBoundingClientRect();
    cursor = [(e.clientX - r.left) / r.width * 512, 108 + (e.clientY - r.top) / r.height * 384];
    lastMove = performance.now();
  }, { passive: true });
})();
