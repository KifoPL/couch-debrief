/* What moves on the landing page. Without this file the page is complete and still: the controls are off in the HTML and
   the CSS hides them. */
import { coachRig } from './john.js';

// what each coach says: first about the last games, then as the answer to each question
const LINES = {
  take: {
    john: 'When you lose, <em>two in three</em> of your shots miss the net.',
    marzipan: "In your wins, <em>58%</em> of your shots are on target. You already have that aim, so let's bring it to the harder games too.",
    jason: '<em>34%</em> on target when you lose, bro. Take a second before you shoot. Okay?',
    vanessa: '<em>Two in three</em> shots miss when you lose. The net was right there, dressed up and waiting.',
    yuki: "<em>Two in three</em> shots miss when you lose. I wasn't keeping track. It was just easy to notice.",
    tm8: '<em>Two in three</em> shots miss when you lose. What are you aiming at?',
  },
  next: {
    john: 'Pick a corner before you shoot. Three of your nine shots were on target in that one.',
    marzipan: 'One small thing: pick a corner before you shoot. You put three on target in that game, and a calm look first should bring a few more.',
    jason: "Pick a corner, then shoot. Three of nine on target last time. That's it, bro.",
    vanessa: 'Pick a corner before you shoot. Three of nine on target is a rehearsal, and I came for the show.',
    yuki: "Pick a corner before you shoot. It was three of nine on target. Do it or don't, I'll be watching the replay anyway.",
    tm8: "Pick a corner before you shoot. Three of nine on target, and the net hasn't moved since you installed the game.",
  },
  goals: {
    john: 'Last back for two of the four. You had 9 boost at 1:12 and none at 3:40. For the other two you were in their third.',
    marzipan: "You were last back for two of them, low on boost both times, and that's a hard spot to save from. For the other two you were up in their third. A small pad on the way back helps a lot.",
    jason: 'Last back for two. 9 boost at 1:12, none at 3:40. Other two, you were in their third. Yeah.',
    vanessa: "Last back for two of the four, with 9 boost at 1:12 and none at 3:40. That's going on stage with no shoes. For the other two you were in their third.",
    yuki: 'Last back for two of the four. 9 boost at 1:12, none at 3:40. For the other two you were in their third. I just happened to write it down.',
    tm8: 'Last back for two of the four, with 9 boost at 1:12 and none at 3:40. For the other two you were in their third, enjoying the view.',
  },
  fault: {
    john: "The replay can't tell me that. It does say six of your nine shots missed and you lost by one. Start there.",
    marzipan: "A replay can't tell me that. You lost by a single goal, so it was close. Taking a moment to aim before each shot is a good place to start.",
    jason: "Can't tell from a replay. Six of nine shots missed, lost by one. Start there, okay?",
    vanessa: "The replay won't say, and I don't gossip. But six of your nine shots missed and you lost by one, so let's start there.",
    yuki: "The replay can't tell me that, so don't look so worried. Six of your nine shots missed and you lost by one. Fix that part first.",
    tm8: "I can't prove it. Six of your nine shots missed and you lost by one, so I have my suspicions.",
  },
  week: {
    john: 'A bit. 46% of your shots are on target this week, up from 41%. Losses are still at 34%.',
    marzipan: "You are. 46% of your shots are on target this week, up from 41%. I'm really glad to see it.",
    jason: 'Yeah. 46% on target, up from 41%. Losses still at 34%. Keep going, bro.',
    vanessa: "You are, and I noticed. 46% on target, up from 41%. Slay. Losses are still at 34%, so we're not done yet.",
    yuki: "A bit. 46% on target, up from 41%. Losses are still at 34%. It's not like I'm proud or anything.",
    tm8: "46% on target, up from 41%. Don't frame it yet. Losses are still at 34%.",
  },
};
const $ = (s, r = document) => r.querySelector(s), $$ = (s, r = document) => [...r.querySelectorAll(s)];
const clamp = (x, a = 0, b = 1) => Math.max(a, Math.min(b, x));
const again = (el, cls) => { el.classList.remove(cls); void el.offsetWidth; el.classList.add(cls); };
const still = matchMedia('(prefers-reduced-motion: reduce)'), narrow = matchMedia('(max-width: 759px)');
const heard = $('.heard');   // what a screen reader hears after a press

/** Puts a coach's words in el, one by one, while the rig's mouth moves. */
function say(el, html, rig, delay) {
  el.innerHTML = html;
  if (still.matches) return;
  const walk = node => {
    for (const n of [...node.childNodes]) {
      if (n.nodeType !== 3) { walk(n); continue; }
      n.replaceWith(...n.textContent.split(/(\s+)/).filter(Boolean).map(p => {
        if (!p.trim()) return p;
        const w = document.createElement('span'); w.className = 'w'; w.textContent = p; return w;
      }));
    }
  };
  walk(el);
  const ws = $$('.w', el), gap = Math.min(95, 2400 / ws.length);
  ws.forEach((w, i) => w.style.setProperty('--d', `${Math.round(delay + i * gap)}ms`));
  if (rig) setTimeout(() => { if (ws[0].isConnected) rig.talk(ws.length * gap + 260); }, delay);
}

// ---------- the room: the bubble hangs over whoever talks, and the other five look at them ----------
const room = $('.room'), sofa = $('.room .sofa'), bubble = $('.bubble'), shelf = $('.shelf'), words = $('.bubble .words'), air = $('.air'), asks = $$('[data-ask]');
const seats = Object.fromEntries($$('.room .seat').map(s => [s.dataset.seat, s])), ids = Object.keys(seats), rigs = {};
ids.forEach((c, i) => { rigs[c] = coachRig($('.john', seats[c]), c, i * 1300); });
let coach = 'john', ask = 'take';
function place() {
  const a = air.getBoundingClientRect(), s = seats[coach].getBoundingClientRect(), x = s.left + s.width / 2 - a.left, w = bubble.offsetWidth;
  const left = narrow.matches ? 0 : clamp(x - w * .36, 0, a.width - w);
  bubble.style.translate = `${left}px`;
  bubble.style.setProperty('--tail', `${narrow.matches ? clamp(x - 14, 34, w - 34) : x - left}px`);
  // on a phone a long answer needs the wall where the shelf hangs, so the shelf slides out
  room.classList.toggle('long', narrow.matches && air.offsetTop + air.offsetHeight - 14 - bubble.offsetHeight < parseFloat(getComputedStyle(shelf).top) + shelf.clientHeight);
}
function speak(delay = 160) {
  const line = LINES[ask][coach], plain = line.replace(/<[^>]+>/g, '');
  words.className = `words ${plain.length < 72 ? 'xl' : plain.length < 118 ? 'l' : 'm'}`;   // short lines are set bigger
  say(words, line, rigs[coach], delay);
  return `${$('b', seats[coach]).textContent}: ${plain}`;
}
function pick(c) {
  rigs[coach].talk(0);
  coach = c;
  for (const s of Object.values(seats)) { s.classList.toggle('on', s === seats[c]); s.classList.remove('hop', 'lean'); }
  again(seats[c], 'hop'); again(bubble, 'again');
  const i = ids.indexOf(c);
  for (const way of [-1, 1]) { const s = seats[ids[i + way]]; if (s) { s.style.setProperty('--way', way); again(s, 'lean'); } }
  heard.textContent = speak(); place(); look();
}
const look = () => ids.forEach(c => rigs[c].look(c === coach ? null : seats[coach]));
// a click counts too: after Back, Safari can have the radio on another coach than the one who talks, and then there is no change event
for (const type of ['click', 'change']) sofa.addEventListener(type, e => {
  if (e.target.tagName !== 'INPUT') return;
  const s = e.target.closest('.seat');
  if (s !== seats[coach]) pick(e.target.value); else if (e.detail && !s.classList.contains('hop')) again(s, 'hop');
});
sofa.addEventListener('animationend', e => e.target.closest('.seat')?.classList.remove('hop', 'lean'));
asks.forEach((b, i) => {
  b.style.setProperty('--n', i); b.setAttribute('aria-pressed', 'false');
  b.addEventListener('click', () => {
    ask = ask === b.dataset.ask ? 'take' : b.dataset.ask;
    for (const x of asks) x.setAttribute('aria-pressed', x.dataset.ask === ask);
    again(bubble, 'again'); heard.textContent = speak(); place();
  });
});
speak(1500); place(); look();
document.fonts.ready.then(place); addEventListener('resize', place);
setTimeout(() => room.classList.remove('enter'), 2400);
// Safari resets the radio buttons just after pageshow
addEventListener('pageshow', () => requestAnimationFrame(() => { $(`input[value="${coach}"]`, sofa).checked = true; }));
// the lamp is a real switch
const lamp = $('.lamp');
lamp.addEventListener('click', () => { const off = room.classList.toggle('dark'); lamp.setAttribute('aria-pressed', !off); again(lamp, 'swing'); });

// ---------- the coaches further down come alive when they are near ----------
const io = 'IntersectionObserver' in window, dl = $('.end .download'), boxRig = new Map();
const start = box => { const rig = coachRig(box, box.dataset.rig, Math.random() * 6000); if ('end' in box.dataset) rig.look(dl); boxRig.set(box, rig); };
const lower = $$('[data-rig]').filter(b => !room.contains(b));
if (io) {
  const near = new IntersectionObserver(es => { for (const e of es) if (e.isIntersecting) { near.unobserve(e.target); start(e.target); } }, { rootMargin: '500px' });
  lower.forEach(b => near.observe(b));
  const rest = new IntersectionObserver(es => { for (const e of es) e.target.classList.toggle('off', !e.isIntersecting); });
  $$('.room, .s6, .end').forEach(s => rest.observe(s));
}
const seen = (el, fn, o) => { if (io) new IntersectionObserver((es, ob) => { if (es.some(e => e.isIntersecting)) { ob.disconnect(); fn(); } }, o).observe(el); };
const ends = lower.filter(b => 'end' in b.dataset);
dl.addEventListener('pointerenter', () => { if (!still.matches) ends.forEach((b, i) => setTimeout(() => again(b.parentElement, 'yay'), i * 70)); });

// ---------- 2. the TV has two channels ----------
const tv = $('.tv'), channels = $$('.remote button');
const flick = () => { if (!still.matches) again(tv, 'flick'); };
for (const b of channels) b.addEventListener('click', () => { tv.dataset.ch = b.dataset.ch; for (const x of channels) x.setAttribute('aria-pressed', x === b); flick(); });
seen(tv, flick, { threshold: .35 });

// ---------- 3. four goals against on the pitch, and Show me ----------
// you and mate: where the cars were; from: where you, the teammate and the ball were some seconds earlier
const GOALS = [
  { cap: 'You were last back, in midfield with 8 boost. Your teammate was in their third.', you: [520, 350], mate: [860, 190], boost: 8, from: [[790, 300], [1040, 150], [760, 330]] },
  { cap: 'You were in their third with 62 boost. Your teammate was in your own third.', you: [900, 400], mate: [230, 230], boost: 62, from: [[1060, 370], [450, 200], [620, 280]] },
  { cap: 'You were last back, in your goalmouth with 12 boost. Your teammate was in your own third too, ahead of you.', you: [96, 330], mate: [300, 180], boost: 12, from: [[380, 390], [540, 150], [560, 330]] },
  { cap: 'You were in your own third. Your teammate was in your own third too, behind you.', you: [300, 410], mate: [150, 210], boost: 0, from: [[560, 430], [390, 140], [500, 300]] },
];
const pitch = $('.pitch'), you = $('.mk.you'), mate = $('.mk.mate'), ball = $('.mk.ball'), ring = $('.ring'), times = $$('.times button'), IN = [26, 318];
const at = (el, [x, y]) => { el.style.transform = `translate(${x}px, ${y}px)`; };
let shown = 0, picked = false, playing = 0;
const land = g => { at(you, g.you); at(mate, g.mate); at(ball, IN); };
const watcher = () => boxRig.get($('.pitchwrap .john'));
function goal(i) {
  const g = GOALS[i]; shown = i;
  clearTimeout(playing); watcher()?.look(); pitch.classList.remove('replay', 'in');
  land(g); mate.classList.toggle('side', g.mate[0] < 250);   // on a phone the label would touch the goal
  ring.setAttribute('stroke-dasharray', `${(g.boost * 2.89).toFixed(1)} 999`);
  $('.cap span').textContent = g.cap;
  times.forEach((b, j) => b.setAttribute('aria-pressed', j === i));
}
times.forEach((b, i) => b.addEventListener('click', () => { picked = true; goal(i); heard.textContent = `${b.textContent}: ${GOALS[i].cap}`; }));
$('.showme').addEventListener('click', () => {
  const g = GOALS[shown]; picked = true; clearTimeout(playing);
  if (still.matches) { pitch.classList.add('in'); return; }
  pitch.classList.remove('in', 'replay'); pitch.classList.add('cut');
  [you, mate, ball].forEach((el, i) => at(el, g.from[i])); void pitch.getBoundingClientRect();
  pitch.classList.remove('cut'); pitch.classList.add('replay'); land(g); watcher()?.look(ball);
  playing = setTimeout(() => { pitch.classList.remove('replay'); pitch.classList.add('in'); watcher()?.look(); }, 2250);
});

// ---------- scenes led by the scroll and the mouse: one frame reads the layout first, then writes ----------
if (io && !still.matches) {
  // 5. Tm8 stamps the crosses
  const nos = $('.nos');
  nos.classList.add('wait'); seen(nos, () => { nos.classList.remove('wait'); again($('.s5 .john'), 'slam'); }, { rootMargin: '0px 0px -22% 0px' });

  const tracks = [];
  /** fn(p, rect), with p from 0 to 1 while the top of el goes from one part of the window's height to another */
  const scrub = (el, from, to, fn) => tracks.push({ el, from, to, fn, on: false });
  let waiting = false;
  const kick = () => { if (!waiting) { waiting = true; requestAnimationFrame(run); } };
  function run() {
    waiting = false;
    const vh = innerHeight, now = tracks.filter(t => t.on), rects = now.map(t => t.el.getBoundingClientRect());
    now.forEach((t, i) => t.fn(clamp((vh * t.from - rects[i].top) / (vh * (t.from - t.to))), rects[i]));
  }

  // 0. the room has depth: its layers leave at different speeds, and shift a little with the mouse
  const layers = $$('[data-k]', room).map(el => ({ el, k: +el.dataset.k, m: +(el.dataset.m || 0) }));
  let mx = 0, my = 0;
  room.addEventListener('pointermove', e => { if (e.pointerType === 'mouse') { mx = e.clientX / innerWidth * 2 - 1; my = e.clientY / innerHeight * 2 - 1; kick(); } }, { passive: true });
  scrub(room, 1, 0, (p, r) => {
    const sy = Math.max(0, -r.top) * (narrow.matches ? .55 : 1);
    for (const { el, k, m } of layers) el.style.transform = `translate(${(mx * m).toFixed(1)}px, ${(sy * k + my * m * .6).toFixed(1)}px)`;
  });

  // 1. the replay rides the cable to John, who watches it come and gets it on his head
  const jbox = $('.s1 .john'), say1 = $('.say1'), words1 = $('.say1 .words'), line1 = words1.innerHTML;
  const rides = $$('.s1 .art svg:not(.john svg)').map(svg => {
    const path = $('.run', svg), tok = $('.tok', svg), L = path.getTotalLength();
    return { path, tok, L, end: path.getPointAtLength(L), to: tok.dataset.land.split(',').map(Number), w: svg.viewBox.baseVal.width };
  });
  let said = false;
  $('.s1').classList.add('scrub');
  scrub($('.s1 .art'), .98, .5, (p, r) => {
    const { path, tok, L, end, to, w } = rides[narrow.matches ? 1 : 0], a = clamp(p / .8), h = clamp((p - .8) / .2), e = path.getPointAtLength(L * a);
    const x = h ? end.x + (to[0] - end.x) * h : e.x, y = h ? end.y - 18 + (to[1] - end.y + 18) * h - Math.sin(Math.PI * h) * 110 : e.y - 18 - Math.abs(Math.sin(a * 26)) * 16;
    tok.setAttribute('transform', `translate(${x.toFixed(1)},${y.toFixed(1)}) rotate(${(8 + (1 - p) * 540).toFixed(1)})`);
    const rig = boxRig.get(jbox), s = r.width / w;
    rig?.look(p < 1 ? [r.left + x * s, r.top + y * s] : null);
    if (p >= 1 && !said) { said = true; say1.classList.add('on'); say(words1, line1, rig, 120); }
    if (p < .9 && said) { said = false; say1.classList.remove('on'); }
  });

  // 3. the ball rolls in over the edge of the pitch, and the goals go by
  const roll = $('.roll'), rollW = () => document.documentElement.clientWidth - roll.clientWidth;
  let far = rollW(); addEventListener('resize', () => { far = rollW(); kick(); });
  scrub($('.s3 .edge'), 1, .2, p => { roll.style.transform = `translate(${(p * far).toFixed(1)}px) rotate(${(p * 900).toFixed(1)}deg)`; });
  scrub(pitch, .8, .12, p => { const i = Math.min(3, Math.floor(p * 4)); if (!picked && i !== shown) goal(i); });

  // 4. fifteen games fill up, then the verdict lands
  const s4 = $('.s4'), dots = $$('.dots i');
  s4.classList.add('scrub');
  scrub($('.dots'), .92, .55, p => { const n = Math.round(p * 15); dots.forEach((d, i) => d.classList.toggle('on', i < n)); s4.classList.toggle('done', p >= 1); });

  const on = new IntersectionObserver(es => { for (const e of es) for (const t of tracks) if (t.el === e.target) t.on = e.isIntersecting; kick(); }, { rootMargin: '30% 0px' });
  for (const t of tracks) on.observe(t.el);
  addEventListener('scroll', kick, { passive: true });

  // 6. the stats travel along the cable to the AI, the replays stay
  const art = $('.s6 .art svg'), way = $('.run', art), chips = $$('.chip', art), len = way.getTotalLength();
  let live = false;
  const flow = t => {
    if (!live) return;
    chips.forEach((c, i) => { const u = (t / 5200 + i / 3) % 1, pt = way.getPointAtLength(len * u); c.setAttribute('transform', `translate(${pt.x.toFixed(1)},${pt.y.toFixed(1)}) scale(${clamp(Math.min(u, 1 - u) * 9).toFixed(2)})`); });
    requestAnimationFrame(flow);
  };
  new IntersectionObserver(es => { const v = es[es.length - 1].isIntersecting; if (v && !live) requestAnimationFrame(flow); live = v; }).observe(art);
}

// ---------- on a phone: send the link to the PC ----------
$('[data-share]').addEventListener('click', async () => {
  const url = 'https://couchdebrief.com/', note = $('[data-shared]');
  if (navigator.share) { try { await navigator.share({ title: 'Couch Debrief', text: 'An AI coach for your Rocket League replays. For Windows.', url }); } catch { /* the visitor closed the share sheet */ } return; }
  try { await navigator.clipboard.writeText(url); note.textContent = 'Link copied. Open it on your PC.'; } catch { note.textContent = 'Open couchdebrief.com on your PC.'; }
});

// a link to one question opens it
const open = () => { const t = location.hash && document.getElementById(location.hash.slice(1)); if (t && t.tagName === 'DETAILS') t.open = true; };
open(); addEventListener('hashchange', open);

for (const b of $$('button[disabled]')) b.disabled = false;
