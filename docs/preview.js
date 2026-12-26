'use strict';

// The 26 frames and 720 ms timing come from the first trick in CatScene.
const coats = [
  ['tora', 'Tora'], ['black', 'Black'], ['calico', 'Calico'],
  ['snowdrop', 'Snowdrop'], ['browntabby', 'Brown tabby'], ['sakura', 'Sakura']
];
const picker = document.querySelector('#coats');
const sprite = document.querySelector('.sprite');
const label = document.querySelector('#name');
const play = document.querySelector('#play');
const reduced = matchMedia('(prefers-reduced-motion: reduce)');
let frame = 0;
function pose(index) {
  sprite.style.backgroundPosition = (index % 7) * 100 / 6 + '% ' + Math.floor(index / 7) * 100 / 3 + '%';
}
function reset() {
  cancelAnimationFrame(frame);
  pose(0);
  play.querySelector('span').textContent = reduced.matches ? 'Next pose' : 'Try a trick';
}
function trick() {
  cancelAnimationFrame(frame);
  if (reduced.matches) {
    pose(sprite.dataset.pose === 'paw' ? 0 : 6);
    sprite.dataset.pose = sprite.dataset.pose === 'paw' ? 'rest' : 'paw';
    return;
  }
  let start;
  function show(now) {
    start ??= now;
    const n = Math.floor((now - start) * 26 / 720);
    if (n >= 26) { pose(0); return; }
    pose(n);
    frame = requestAnimationFrame(show);
  }
  frame = requestAnimationFrame(show);
}
let request = 0;
for (const [slug, name] of coats) {
  const button = document.createElement('button');
  button.type = 'button';
  button.title = name;
  button.setAttribute('aria-label', name);
  button.setAttribute('aria-pressed', String(slug === 'tora'));
  const icon = new Image(32,32);
  icon.src = 'cats/' + slug + '-head.png';
  icon.alt = '';
  button.append(icon);
  button.addEventListener('click', async () => {
    const seq = ++request;
    const sheet = new Image();
    sheet.src = 'cats/' + slug + '.png';
    try { await sheet.decode(); }
    catch {
      if (seq === request) label.textContent = 'Try again';
      return;
    }
    if (seq !== request) return;
    for (const item of picker.children) item.setAttribute('aria-pressed', String(item === button));
    label.textContent = name;
    sprite.setAttribute('aria-label', name + ' coat');
    sprite.style.backgroundImage = 'url("' + sheet.src + '")';
    reset();
    sprite.dataset.pose = 'rest';
    if (!reduced.matches) trick();
  });
  picker.append(button);
}
reduced.addEventListener('change', reset);
reset();
play.addEventListener('click', trick);
play.hidden = picker.hidden = false;
