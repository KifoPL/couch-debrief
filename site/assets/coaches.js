/* The five coaches beside John, on the rig in john.js: how each one looks and their idle clip. Ported from the approved
   character art and animation of the app. john.js loads this when the visitor first reaches for the picker. */
export default ({ DEF, LIDS, BROWS, MOUTH, JOHN, nums, breath, blinks, looks, compile, curves, f }) => {
  // ---------- shapes the clips use beside John's ----------
  const CLOSED = [6, 6, 14, 6, 6, 14, 6, 6, 14, 6, 6, 14], HAPPY = [10, 10, -34, 10, 10, -34, 10, 10, -34, 10, 10, -34];
  const ROAST = [-34, -4, 0, 48, 48, -4, -4, -34, 0, 48, 48, -4], ANGRY = [0, 5, 13, 0, 5, -13], O = MOUTH.o.slice(0, 26);
  const SMILE = nums('M-34,-2 C-22,5 -10,8 0,8 C10,8 22,5 34,-2 C26,10 12,15 0,15 C-12,15 -26,10 -34,-2 Z');
  const CHUCKLE = nums('M-30,-6 C-18,-3 -8,-2 0,-2 C8,-2 18,-3 30,-6 C28,10 16,20 0,20 C-16,20 -28,10 -30,-6 Z');
  const SMIRK = nums('M-34,4 C-22,8 -8,9 4,7 C16,5 30,-4 40,-16 C32,0 18,12 4,13 C-10,14 -24,11 -34,4 Z');
  const SNARL = nums('M-48,-12 C-30,-6 -14,-4 0,-4 C16,-4 34,-10 52,-22 C48,8 28,30 2,30 C-24,30 -44,12 -48,-12 Z');

  // ---------- track helpers ----------
  /** a and b in turn, every P ms */
  const beat = (t0, t1, P, a, b) => { const k = []; for (let t = t0, i = 0; t <= t1; t += P, i++) k.push([t, i % 2 ? b : a]); return k; };
  const AWAY = [432, 392, 0, 0];   // the right hand, tucked into the grip: x, y, deg, scale

  // ---------- drawing helpers ----------
  const eyeCap = (ink, dish, well, hi = 5.5) => `<circle r="27" fill="${ink}"/><circle r="16" fill="${dish}"/><circle cx="-9" cy="-9" r="${hi}" fill="${well}"/>`;
  const plus = c => `<path d="M70,274 h14 v-14 h16 v14 h14 v16 h-14 v14 h-16 v-14 h-14 Z" fill="${c}" stroke="${c}" stroke-width="6" stroke-linejoin="round"/>`;
  const MITT = 'M-30,2 C-30,-18 -16,-32 2,-32 C13,-32 22,-27 27,-18 C33,-25 44,-20 43,-10 C42,-2 35,3 31,7 C29,22 16,32 0,32 C-17,32 -30,19 -30,2 Z';
  /** The right hand: a floating mitt. behind and over are the coach's own extras. */
  const hand = (o, behind = '', over = '') => `<g id="${o.id}-hand"><path transform="translate(0,8)" d="${MITT}" fill="${o.shade}"/>${behind}`
    + `<path d="${MITT}" fill="${o.shell}" stroke="${o.shade}" stroke-width="5" stroke-linejoin="round"/><path d="M24,-13 C20,-6 20,2 24,8" fill="none" stroke="${o.shade}" stroke-width="5" stroke-linecap="round"/>${over}</g>`;
  const both = part => `${part('')}${part('translate(512,0) scale(-1,1)')}`;

  // ---------- small effects around a coach: [kind, start, length, x, y, dx, dy, scale] in the scene ----------
  const FX = {
    heart: '<path d="M0,20 C-14,9 -20,2 -20,-6 C-20,-17 -6,-20 0,-9 C6,-20 20,-17 20,-6 C20,2 14,9 0,20 Z" fill="#FF6F9C"/>',
    note: '<path d="M-4,14 L-4,-16 L14,-20 L14,8" fill="none" stroke="#FFF0C2" stroke-width="5" stroke-linejoin="round"/><ellipse cx="-10" cy="14" rx="8" ry="6" fill="#FFF0C2"/><ellipse cx="8" cy="9" rx="8" ry="6" fill="#FFF0C2"/>',
    spark: '<path d="M0,-20 L5,-5 L20,0 L5,5 L0,20 L-5,5 L-20,0 L-5,-5 Z" fill="#FFE27A"/>',
    flame: '<path d="M0,-26 C4,-12 18,-6 16,10 C14,24 -14,24 -16,10 C-17,2 -8,-2 -8,-10 C-4,-8 -2,-14 0,-26 Z" fill="#FF7A2F"/><path d="M0,-4 C3,2 9,4 8,12 C6,20 -6,20 -8,12 C-8,6 -2,4 0,-4 Z" fill="#FFD84A"/>',
    puff: '<circle cx="-8" cy="3" r="9" fill="#D9E6F5"/><circle cx="5" cy="-3" r="11" fill="#D9E6F5"/><circle cx="14" cy="6" r="7" fill="#D9E6F5"/>',
  };
  function drawFx(o, t, $) {
    const at = back => o.fx.filter(e => (e[0] === 'flame') === back).map(([kind, start, length, x, y, dx, dy, s]) => {
      const u = (t - start) / length;
      if (u <= 0 || u >= 1) return '';
      if (x === 'tip') {   // at the tip of the raised finger
        const p = new DOMPoint(0, -66).matrixTransform($('fx').getCTM().inverse().multiply($('hand').getCTM()));
        x = p.x; y += p.y;
      }
      const e = 1 - (1 - u) * (1 - u), spark = kind === 'spark', sway = kind === 'heart' || kind === 'note' ? 7 * Math.sin(u * 7 + x) : 0;
      const k = s * (spark ? Math.sin(Math.PI * u) : .4 + .6 * Math.min(1, u * 4)), flicker = kind === 'flame' ? 1 + .15 * Math.sin(t / 45 + x) : 1;
      return `<g opacity="${f(Math.min(1, u * 7, (1 - u) * 3.5))}" transform="translate(${f(x + dx * e + sway)},${f(y + dy * e)}) rotate(${f(spark ? u * 50 : 8 * Math.sin(u * 6 + x))}) scale(${f(k)},${f(k * flicker)})">${FX[kind]}</g>`;
    }).join('');
    for (const [id, back] of [['fx', false], ['fx-back', true]]) { const s = at(back); if (s || $(id).firstChild) $(id).innerHTML = s; }
  }

  /** A coach: John's parts and rest values where they name none of their own. */
  function coach(o, rest, tracks) {
    o = { ...JOHN, svg: null, talk: ['mouth', O], clipEyes: true, fx: [], ...o };
    o.def = { ...DEF, handR: AWAY, ...rest };
    o.ch = compile(tracks);
    o.lidRest = rest.look[1];
    const own = o.draw;
    o.draw = (set, v, co, $) => {
      const X = Math.max(-40, Math.min(40, co[0])), Y = Math.max(-40, Math.min(40, co[1]));   // how far the cable tip has swung: hair, tails and horns follow it
      if (o.tip) set('tip', 'transform', `translate(${f(o.cable[6][0] + co[0])},${f(o.cable[6][1] + co[1])}) rotate(${f(X * .5)})`);
      if (o.hand) {
        const [x, y, r, s] = v.handR;
        set('hand', 'display', s > .02 ? 'inline' : 'none');
        set('hand', 'transform', `translate(${f(x)},${f(y)}) rotate(${f(r)}) scale(${f(-s)},${f(s)})`);
      }
      if (own) own(set, v, X, Y, $);
      if (o.fx.length) drawFx(o, v.t, $);
    };
    if (o.hand) o.front = (o.front || '') + o.hand;
    return o;
  }

  // ---------- Marzipan: hums along, a heart floats up ----------
  const pink = '#D4497C', rosy = [0, 2];
  const heart = 'M166,72 C152,61 146,54 146,46 C146,35 160,32 166,43 C172,32 186,35 186,46 C186,54 180,61 166,72 Z';
  const mBrows = [0, -7, -4, 0, -7, 4], mLids = [-48, -48, -6, 34, 34, -16, -48, -48, -6, 34, 34, -16];
  const mMouth = nums('M-24,-5 C-14,4 -7,7 0,7 C7,7 14,4 24,-5 C19,11 9,17 0,17 C-9,17 -19,11 -24,-5 Z');
  const marzipan = coach({
    id: 'marzipan', len: .965, shell: '#FF9CB4', shade: pink, cap: eyeCap('#1D1B38', '#8A4B6E', '#FFF9F2', 8), talk: ['mouth', CHUCKLE],
    path: 'M256,122 L350,122 C424,122 462,152 470,214 C477,270 492,322 486,370 C480,426 422,440 392,406 C370,380 360,350 316,350 L196,350 C152,350 142,380 120,406 C90,440 32,426 26,370 C20,322 35,270 42,214 C50,152 88,122 162,122 Z',
    cable: [[256, 126, 0], [256, 96, .08], [250, 74, .22], [226, 66, .42], [208, 60, .68], [194, 70, .84], [170, 56, 1]],
    tip: `<g id="marzipan-tip"><path transform="translate(-10,-14) rotate(-10) scale(1.9) translate(-166,-52)" d="${heart}" fill="${pink}"/></g>`,
    details: `<path d="M92,306 C76,293 68,284 68,274 C68,260 86,256 92,269 C98,256 116,260 116,274 C116,284 108,293 92,306 Z" fill="${pink}"/><circle cx="410" cy="298" r="14" fill="#FFF3D6"/><circle cx="438" cy="270" r="14" fill="#FFF3D6"/><ellipse cx="158" cy="285" rx="24" ry="12" fill="#F26B97"/><ellipse cx="354" cy="285" rx="24" ry="12" fill="#F26B97"/>`,
    fx: [['heart', 2900, 1900, 330, 130, 30, -60, .7]],
  }, { look: rosy, 'cap.s': 1.12, lids: mLids, brows: mBrows, mouth: mMouth }, {
    ...breath(2, .02), ...blinks([1500, 5200, 7300]),
    'body.rot': beat(-2000, 10000, 2000, -3, 3), 'body.x': beat(-1900, 10100, 2000, -5, 5), 'cable+hum': beat(-1000, 9000, 1000, [-10, -2], [10, -4]),
    lids: [[0, mLids], [2000, mLids], [2300, HAPPY], [4200, HAPPY], [4500, mLids]], mouth: [[0, mMouth], [1900, mMouth], [2250, SMILE], [4300, SMILE], [4700, mMouth]],
    look: looks(rosy, [[900, -9, 3], [1800, 0, 2], [5000, 9, -3], [6300, 0, 2]]),
  });

  // ---------- Jason: headphones on, nods to the beat ----------
  const jBrows = [0, 3, -3, 0, 3, 3], jLids = [-14, -14, 10, 60, 60, 0, -14, -14, 10, 60, 60, 0];
  const jMouth = nums('M-22,-3 C-12,1 -6,2 0,2 C6,2 12,1 22,-3 C13,5 6,6 0,6 C-6,6 -13,5 -22,-3 Z');
  const jason = coach({
    id: 'jason', len: 1.03, shell: '#36A053', shade: '#186030', cap: eyeCap('#1D1B38', '#1F6B3A', '#FFF9F2'), noCable: true,
    back: '<g id="jason-back"><path d="M34,176 C34,82 134,34 256,34 C378,34 478,82 478,176" fill="none" stroke="#D9C07E" stroke-width="24" stroke-linecap="round"/></g>',
    details: plus('#186030') + '<circle cx="410" cy="298" r="13" fill="#FFF0C2"/><circle cx="438" cy="270" r="13" fill="#FFF0C2"/>',
    front: '<rect x="6" y="160" width="48" height="108" rx="22" fill="#D9C07E"/><rect x="36" y="176" width="12" height="76" rx="6" fill="#9C8040"/><rect x="458" y="160" width="48" height="108" rx="22" fill="#D9C07E"/><rect x="464" y="176" width="12" height="76" rx="6" fill="#9C8040"/>',
    hand: hand({ id: 'jason', shell: '#36A053', shade: '#186030' }),
    draw: (set, v, X, Y) => set('back', 'transform', `translate(0,${f(Y * .12)})`),
    fx: [0, 1, 2, 3, 4, 5].map(i => ['note', 900 + i * 1000, 1700, i % 2 ? 420 : 40, 150, i % 2 ? 40 : -34, -70, .95]),
  }, { look: [0, 7], lids: jLids, brows: jBrows, mouth: jMouth }, {
    ...blinks([6900]),
    'body.rot': beat(-500, 8500, 500, -2.6, 2.6), 'body.sq': beat(-250, 8250, 250, -.032, .014), 'face+bob': beat(-190, 8310, 250, [0, 4], [0, -2]), 'cable+bob': beat(-150, 8350, 250, [0, 14], [0, -8]),
    lids: [[0, jLids], [1200, jLids], [1600, CLOSED], [4900, CLOSED], [5200, jLids]], brows: [[0, jBrows], [1300, jBrows], [1700, BROWS.up], [4900, BROWS.up], [5300, jBrows]],
    mouth: [[0, jMouth], [1300, jMouth], [1700, SMILE], [5000, SMILE], [5400, jMouth]], look: looks([0, 7], [[5700, -9, 6], [6600, 0, 7]]),
    handR: [[0, AWAY], [1500, AWAY], [1750, [520, 372, 20, 1], 'back'], ...beat(2000, 5500, 250, [520, 394, 12, 1], [520, 366, 24, 1]), [5900, AWAY, 'in']],
  });

  // ---------- Vanessa: checks her nails, blows a kiss, pats her hair ----------
  // Lips, never an outline: outer shape (6 curves), opening (4), teeth (4), shine (1). Closed, the opening lies on the lip line.
  const lips = s => {
    const p = s.line ? nums(s.line) : [], at = i => [p[i * 2], p[i * 2 + 1]], low = i => [p[i * 2], p[i * 2 + 1] + 2];
    const gap = s.gap ? nums(s.gap) : [...p, ...low(5), ...low(4), ...low(3), ...low(2), ...low(1), ...at(0)];
    return [...nums(s.lips), ...gap, ...(s.teeth ? nums(s.teeth) : new Array(26).fill(0)), ...nums(s.shine)];
  };
  const LIPS = {
    rest: lips({ lips: 'M-46,-18 C-34,-22 -24,-29 -14,-27 C-8,-25 -5,-20 0,-18 C6,-22 12,-24 20,-20 C30,-14 38,-7 46,-3 C34,18 16,30 -5,28 C-26,26 -40,6 -46,-18 Z',
      line: 'M-42,-15 C-28,-3 -14,1 0,-1 C14,1 30,1 42,-2', shine: 'M-16,15 C-8,19 2,19 11,15' }),
    kiss: lips({ lips: 'M-21,3 C-17,-8 -13,-17 -7,-17 C-3,-17 -1,-12 0,-11 C1,-12 3,-17 7,-17 C13,-17 17,-8 21,3 C16,15 9,21 0,21 C-9,21 -16,15 -21,3 Z',
      line: 'M-12,3 C-8,1 -4,3 0,2 C4,3 8,1 12,3', shine: 'M-6,12 C-2,14 2,14 6,12' }),
    proud: lips({ lips: 'M-54,-15 C-38,-20 -24,-29 -13,-27 C-6,-26 -3,-20 0,-19 C3,-20 6,-26 13,-27 C24,-29 38,-20 54,-15 C44,20 26,38 0,38 C-26,38 -44,20 -54,-15 Z',
      gap: 'M-41,-11 C-28,-11 -13,-14 0,-9 C13,-14 28,-11 41,-11 C33,11 18,20 0,20 C-18,20 -33,11 -41,-11 Z', teeth: 'M-35,-8 C-24,-8 -12,-10 0,-6 C12,-10 24,-8 35,-8 C30,2 17,5 0,5 C-17,5 -30,2 -35,-8 Z', shine: 'M-13,29 C-5,32 3,32 10,30' }),
  };
  const violet = '#8B45E6', plum = '#4E1C96';
  const nail = 'fill="#FF2F7D" stroke="#A3124F" stroke-width="2.5" stroke-linejoin="round"';
  const fingers = [[-20, -20, -26, .9], [-5, -28, -8, 1], [11, -26, 10, .95]].map(([x, y, r, k]) => `<g transform="translate(${x},${y}) rotate(${r}) scale(${k})"><rect x="-9" y="-17" width="18" height="34" rx="9" fill="${violet}" stroke="${plum}" stroke-width="5"/><path d="M-7,-8 C-8,-24 -5,-40 0,-48 C5,-40 8,-24 7,-8 C4,-4 -4,-4 -7,-8 Z" ${nail}/><path d="M-2.5,-15 C-3,-24 -2,-31 0,-37" fill="none" stroke="#FFB8D4" stroke-width="3" stroke-linecap="round"/></g>`).join('');
  const vBrows = [0, -13, 0, 0, -17, -6], vLids = [-4, -4, -6, 52, 52, -4, -4, -4, -6, 52, 52, -4], down = [6, 6, 0, 56, 56, 0, 6, 6, 0, 56, 56, 0], vLook = [15, -3];
  const vanessa = coach({
    id: 'vanessa', len: 1.05, shell: violet, shade: plum, cap: eyeCap('#1D1B38', '#B07CFF', '#FFF9F2'), lid: '#FF4FA0', noCable: true, talk: ['lips', LIPS.proud],
    back: '<g id="vanessa-back"><path d="M74,196 C14,146 48,62 122,76 C126,22 200,4 240,34 C276,-4 362,6 370,62 C452,50 502,140 438,196 Z" fill="#FFC531"/><path d="M122,76 C146,70 168,80 178,94 M240,34 C262,40 274,54 276,74 M370,62 C352,62 338,70 330,84" fill="none" stroke="#E59F12" stroke-width="9" stroke-linecap="round"/></g>',
    details: plus('#FFC531') + '<path d="M408,282 L412.8,295.2 L426,300 L412.8,304.8 L408,318 L403.2,304.8 L390,300 L403.2,295.2 Z M440,250 L444.8,263.2 L458,268 L444.8,272.8 L440,286 L435.2,272.8 L422,268 L435.2,263.2 Z" fill="#FFC531" stroke="#FFC531" stroke-width="3" stroke-linejoin="round"/><ellipse cx="152" cy="282" rx="28" ry="12" transform="rotate(18 152 282)" fill="#FF6FB0"/><ellipse cx="360" cy="282" rx="28" ry="12" transform="rotate(-18 360 282)" fill="#FF6FB0"/><circle cx="316" cy="272" r="6" fill="#1D1B38"/>',
    lash: '<path id="ID" fill="none" stroke="#1D1B38" stroke-width="7" stroke-linecap="round" stroke-linejoin="round"/>',
    mouth: `<path id="vanessa-lip-shadow" transform="translate(0,9)" fill="${plum}" stroke="${plum}" stroke-width="6" stroke-linejoin="round"/><path id="vanessa-lip-out" fill="#FF2F7D" stroke="#FF2F7D" stroke-width="4" stroke-linejoin="round"/><path id="vanessa-lip-gap" fill="#6B0F45" stroke="#6B0F45" stroke-width="4" stroke-linejoin="round"/><path id="vanessa-lip-teeth" fill="#FFF9F2"/><path id="vanessa-lip-shine" fill="none" stroke="#FFB8D4" stroke-width="6" stroke-linecap="round"/>`,
    hand: hand({ id: 'vanessa', shell: violet, shade: plum }, fingers, `<path transform="translate(40,-14) rotate(52)" d="M-6,2 C-7,-10 -4,-22 0,-28 C4,-22 7,-10 6,2 C3,5 -3,5 -6,2 Z" ${nail}/>`),
    draw(set, v, X, Y) {
      const L = v.lips, outer = curves(L, 0, 6) + ' Z';
      set('back', 'transform', `translate(${f(X * .3)},${f(Y * .25)}) rotate(${f(X * .22)} 256 160)`);
      set('lip-shadow', 'd', outer); set('lip-out', 'd', outer);
      set('lip-gap', 'd', curves(L, 38, 4) + ' Z'); set('lip-teeth', 'd', curves(L, 64, 4) + ' Z'); set('lip-shine', 'd', curves(L, 90, 1));
    },
    eye(set, side, U) {   // three lashes that ride the edge of the lid
      const sg = side === 'left' ? -1 : 1, A = [[U.xr, U.yr], [.4 * U.xr, U.yr + U.sag], [.4 * U.xl, U.yl + U.sag], [U.xl, U.yl]];
      let d = '';
      for (const [out, deg, length] of [[20, 8, 34], [34, 30, 40], [47, 52, 36]]) {
        const x = sg * out, q = deg * Math.PI / 180;
        let y = Math.max(-Math.sqrt(54 * 54 - x * x), A[sg > 0 ? 0 : 3][1]), best = 1e9;
        if (x >= U.xl && x <= U.xr) for (let i = 0; i <= 60; i++) {
          const t = i / 60, u = 1 - t, at = j => u * u * u * A[0][j] + 3 * u * u * t * A[1][j] + 3 * u * t * t * A[2][j] + t * t * t * A[3][j], off = Math.abs(at(0) - x);
          if (off < best) { best = off; y = at(1); }
        }
        d += `M${f(x)},${f(y)} Q${f(x + sg * Math.sin(.3 * q) * .55 * length)},${f(y - Math.cos(.3 * q) * .55 * length)} ${f(x + sg * Math.sin(q) * length)},${f(y - Math.cos(q) * length)} `;
      }
      set('lash-' + side, 'd', d);
    },
    fx: [['spark', 2750, 700, 392, 240, 0, 0, .9]],
  }, { look: vLook, lids: vLids, brows: vBrows, lips: LIPS.rest }, {
    ...breath(2, .02), ...blinks([[4200, 'double'], 4800, 7300]),
    handR: [[0, AWAY], [500, AWAY], [850, [470, 300, -16, 1.25], 'back'], [1500, [470, 300, -16, 1.25]], [1800, [470, 296, 22, 1.25]], [2300, [470, 298, -10, 1.25]], [2700, [410, 336, -20, 1.25]], [3500, [410, 336, -20, 1.25]], [3900, [470, 300, 10, 1.2]],
      [4900, [440, 68, 0, 1.1]], [5100, [440, 92, 0, 1.1]], [5320, [440, 66, 0, 1.1]], [5540, [440, 92, 0, 1.1]], [5760, [440, 66, 0, 1.1]], [6300, AWAY, 'in']],
    look: looks(vLook, [[650, 21, 12], [2700, 12, 18], [3900, 0, 3], [5000, 14, -16], [6100, 15, -3]]),
    lids: [[0, vLids], [700, vLids], [900, down], [3700, down], [4000, vLids], [4900, vLids], [5100, LIDS.alert], [6000, LIDS.alert], [6300, vLids]],
    lips: [[0, LIPS.rest], [2600, LIPS.rest], [2800, LIPS.kiss], [3500, LIPS.kiss], [3800, LIPS.rest], [6000, LIPS.rest], [6300, LIPS.proud], [7000, LIPS.proud], [7400, LIPS.rest]],
    'body.rot': [[0, 0], [700, 0], [1300, 4], [3700, 4], [4500, -3], [5900, -5], [6900, 0]], 'cable+hair': [[0, [0, 0]], [4980, [0, 0]], [5110, [0, 18]], [5320, [0, 0]], [5550, [0, 18]], [5800, [0, 0]]],
  });

  // ---------- Yuki: glances over, looks away, whistles ----------
  const yBrows = [0, -3, 4, 0, -3, -4], yLids = [-36, -26, -4, 50, 50, -6, -26, -36, -4, 50, 50, -6], yLook = [-10, 3];
  const yMouth = nums('M-14,7 C-9,-2 -4,-5 0,-5 C4,-5 9,-2 14,7 C9,3 4,1 0,1 C-4,1 -9,3 -14,7 Z');
  const tail = (id, flip) => `<g id="yuki-tail-${id}"><g transform="${flip}translate(140,140) scale(1.2) translate(-124,-140)"><path d="M124,140 C118,100 92,72 62,74 C30,76 8,112 8,150 C8,170 12,186 18,198 C24,170 36,150 54,138 C72,126 92,132 108,148 Z" fill="#3F7FBF"/><path d="M66,92 C44,98 30,120 25,150" fill="none" stroke="#6FA9DB" stroke-width="8" stroke-linecap="round"/></g></g>`;
  const yuki = coach({
    id: 'yuki', len: .95, shell: '#9AD4F5', shade: '#3F7FBF', well: '#FFFFFF', lineWidth: 12, capMax: 15, noCable: true,
    cap: '<ellipse rx="31" ry="38" fill="#1D1B38"/><ellipse cy="3" rx="25" ry="31" fill="#2F6FC4"/><path d="M-24,10 C-20,42 20,42 24,10 C12,18 -12,18 -24,10 Z" fill="#8FE0FF"/><ellipse cy="2" rx="11" ry="16" fill="#1D1B38"/><ellipse cx="-11" cy="-14" rx="10" ry="12" fill="#fff"/><circle cx="12" cy="17" r="5.5" fill="#fff"/>',
    back: tail('left', '') + tail('right', 'translate(512,0) scale(-1,1) '),
    front: '<circle cx="112" cy="130" r="17" fill="#27356B"/><circle cx="400" cy="130" r="17" fill="#27356B"/>',
    details: `<g fill="none" stroke="#F7FBFF" stroke-width="7" stroke-linecap="round" stroke-linejoin="round">${[0, 60, 120].map(a => `<path d="M0,-22 V22 M-7,-19 L0,-12 L7,-19 M-7,19 L0,12 L7,19" transform="translate(92,282) rotate(${a})"/>`).join('')}</g><path d="M410,283 l15,15 l-15,15 l-15,-15 Z M438,255 l15,15 l-15,15 l-15,-15 Z" fill="#F7FBFF"/>`
      + '<ellipse id="yuki-blush-1" cx="158" cy="285" rx="28" ry="13" fill="#FF7FA6" fill-opacity=".45"/><ellipse id="yuki-blush-2" cx="354" cy="285" rx="28" ry="13" fill="#FF7FA6" fill-opacity=".45"/><path id="yuki-blush-3" d="M147,274 L137,294 M163,274 L153,294 M179,274 L169,294 M343,274 L333,294 M359,274 L349,294 M375,274 L365,294" stroke="#FF7FA6" stroke-width="8" stroke-linecap="round"/>',
    lash: '<path id="ID" fill="#1D1B38" stroke="#1D1B38" stroke-width="5" stroke-linecap="round" stroke-linejoin="round"/>',
    draw(set, v, X, Y) {
      set('tail-left', 'transform', `rotate(${f(X * .55 - Y * .7)} 124 138)`); set('tail-right', 'transform', `rotate(${f(X * .55 + Y * .7)} 388 138)`);
      for (const i of [1, 2, 3]) set('blush-' + i, 'opacity', f(v.blush));
    },
    eye(set, side, U) {   // one flick at the outer corner, gone when the eye is wide open
      const sg = side === 'left' ? -1 : 1, x = sg < 0 ? U.xl : U.xr, y = sg < 0 ? U.yl : U.yr;
      set('lash-' + side, 'd', (U.yl + U.yr) / 2 < -48 ? '' : `M${f(x - sg * 4)},${f(y)} L${f(x + sg * 22)},${f(y - 13)} L${f(x + sg * 10)},${f(y + 9)} Z`);
    },
    fx: [['note', 4300, 1500, 150, 200, -50, -60, .6]],
  }, { look: yLook, lids: yLids, brows: yBrows, mouth: yMouth, blush: 1 }, {
    ...breath(2, .02), ...blinks([600, 2450, 5800, 7000]),
    look: looks(yLook, [[1100, 10, 4], [2550, -10, 3], [5500, -4, 4], [6300, ...yLook]]), 'cap.s': [[0, 1], [1100, 1], [1500, 1.08], [2500, 1.08], [3000, 1]],
    lids: [[0, yLids], [1100, yLids], [1400, LIDS.alert], [2400, LIDS.alert], [2800, yLids]], brows: [[0, yBrows], [1100, yBrows], [1500, BROWS.up], [2500, BROWS.up], [2900, yBrows]],
    mouth: [[0, yMouth], [1200, yMouth], [1600, SMILE], [2500, SMILE], [2900, yMouth], [3700, yMouth], [3900, O], [5300, O], [5600, yMouth]],
    'mouth.s': [[0, [1, 1]], [3700, [1, 1]], [3900, [.7, .7]], [4300, [.9, .9]], [4800, [.7, .7]], [5400, [1, 1]]],
    'body.rot': [[0, 0], [1000, 0], [1600, 4], [2400, 4], [3000, -3], [4300, -4], [5400, -2], [6300, 0]], blush: [[0, .55], [1200, .55], [2000, .85], [4800, .85], [6500, .55]],
  });

  // ---------- Tm8: drums his fingers, lights one, blows it out ----------
  const red = '#FF3148', night = '#1C0812', tBrows = [0, 2, 12, 0, -2, -12], tLids = [-34, -8, 0, 48, 48, -5, -8, -34, 0, 48, 48, -5], tLook = [6, 6];
  const tMouth = nums('M-46,-6 C-26,-4 -6,-4 8,-8 C24,-12 38,-18 50,-26 C50,4 32,30 4,30 C-22,30 -42,14 -46,-6 Z');
  const tm8 = coach({
    id: 'tm8', len: .985, shell: '#5A1230', shade: red, ink: night, well: '#FFE9A6', line: red, mouthLine: red, mouthShadow: night, outline: red, cap: eyeCap(night, red, '#FFE9A6'), cableWidth: 12, talk: ['mouth', SMIRK],
    brow: 'M-46,-14 L-34,-26 L34,-26 L46,-14 L46,20 L-46,20 Z',
    path: 'M162,122 L350,122 L424,138 L464,180 L474,250 L488,338 L478,388 L440,424 L402,400 L356,350 L156,350 L110,400 L72,424 L34,388 L24,338 L38,250 L48,180 L88,138 Z',
    cable: [[256, 126, 0], [256, 98, .08], [230, 92, .22], [238, 70, .42], [245, 52, .68], [266, 58, .84], [280, 40, 1]],
    back: both(flip => `<g transform="${flip}"><path d="M92,146 C64,108 66,62 98,24 C102,60 120,92 148,126 Z" fill="#DD1F3A"/></g>`),
    tip: `<g id="tm8-tip"><path transform="rotate(35)" d="M0,-36 L27,10 L0,-1 L-27,10 Z" fill="${red}" stroke="${red}" stroke-width="6" stroke-linejoin="round"/></g>`,
    details: `<path d="M70,274 h14 v-14 h16 v14 h14 v16 h-14 v14 h-16 v-14 h-14 Z" transform="rotate(45 92 282)" fill="${red}"/>` + [[422, 262], [422, 302], [402, 282], [442, 282]].map(([x, y]) => `<circle cx="${x}" cy="${y}" r="9" fill="#FFB02E"/>`).join(''),
    fangs: '<path id="tm8-fang-left" fill="#FFE9A6"/><path id="tm8-fang-right" fill="#FFE9A6"/>',
    hand: hand({ id: 'tm8', shell: '#5A1230', shade: red }, `<g id="tm8-finger"><rect x="-11" y="-66" width="22" height="56" rx="11" fill="#5A1230" stroke="${red}" stroke-width="5"/></g>`),
    draw(set, v) {   // two fangs hang from the upper edge of the mouth and shrink as it closes
      const m = v.mouth, mid = (px, py, o) => [0, 1].map(i => .125 * (i ? py : px) + .375 * m[o + i] + .375 * m[o + 2 + i] + .125 * m[o + 4 + i]);
      const a = mid(m[0], m[1], 2), b = mid(m[6], m[7], 8), h = Math.min(19, Math.max(0, m[19] - (a[1] + b[1]) / 2 - 8) * .65);
      const fang = ([x, y]) => h < 3 ? 'M0,0' : `M${f(x - 9)},${f(y + 2)} L${f(x + 9)},${f(y + 2)} L${f(x)},${f(y + 2 + h)} Z`;
      set('fang-left', 'd', fang(a)); set('fang-right', 'd', fang(b));
      set('finger', 'transform', `translate(0,${f((1 - v.finger) * 45)})`);
    },
    fx: [['spark', 3350, 350, 'tip', -8, 0, 0, 1], ['flame', 3450, 2750, 'tip', -34, 0, 0, 1.8], ['flame', 3900, 900, 'tip', -50, -8, -60, .6], ['flame', 4700, 900, 'tip', -50, 8, -60, .6], ['puff', 6060, 900, 'tip', -20, 16, -40, .9]],
  }, { look: tLook, 'cap.s': .85, lids: tLids, brows: tBrows, mouth: tMouth, finger: 0 }, {
    ...breath(2, .02), ...blinks([2700, 7300]), 'cable+swish': beat(-800, 8800, 800, [-24, 4], [24, -4]),
    look: looks(tLook, [[700, -16, 6], [1900, 14, 8], [3400, 19, -6], [4700, 0, 8], [5400, 19, -6], [6600, ...tLook]]), lids: [[0, tLids], [600, tLids], [800, LIDS.sly], [3200, LIDS.sly], [3450, ROAST, 'back'], [6300, ROAST], [6800, tLids]],
    brows: [[0, tBrows], [3250, tBrows], [3450, BROWS.up, 'back'], [4500, BROWS.up], [4750, ANGRY, 'back'], [5300, ANGRY], [5600, BROWS.up], [6300, BROWS.up], [6800, tBrows]],
    mouth: [[0, tMouth], [600, tMouth], [800, SMIRK], [3300, SMIRK], [3550, SNARL, 'back'], [5600, SNARL], [5800, O], [6150, O], [6350, SMIRK], [7000, SMIRK], [7400, tMouth]],
    'body.rot': [[0, 0], [800, -3], [1800, -3], [2300, 3], [3200, 3], [3600, -4], [4700, -5], [5500, 3], [5800, -2], [6020, 7, 'out'], [6500, 3], [7300, 0]],
    finger: [[0, 0], [3050, 0], [3300, 1], [6300, 1], [6600, 0]],
    handR: [[0, AWAY], [300, AWAY], [600, [516, 376, 16, 1.05], 'back'], ...beat(800, 2800, 110, [516, 388, 6, 1.05], [516, 370, 20, 1.05]), [3250, [486, 278, 0, 1.15], 'back'], [6350, [486, 278, 0, 1.15]], [6900, AWAY, 'in']],
  });

  return { marzipan, jason, vanessa, yuki, tm8 };
};
