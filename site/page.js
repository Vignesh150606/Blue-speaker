// On an Android phone, offer the Android download first and leave out the code that opens this page on a phone.
if (/Android/i.test(navigator.userAgent)) document.documentElement.classList.add('phone');

// The loudspeaker: holes that swell as a wave passes, once on arrival and again on each click.
// The ring around it turns as the volume does in the apps, and makes the waves stronger.
const canvas = document.getElementById('speaker');
const draw = canvas.getContext('2d');
const still = matchMedia('(prefers-reduced-motion: reduce)');
const RINGS = 17, TRAVEL = 1500, WIDTH = 0.2;
const START = Math.PI * 3 / 4, SWEEP = Math.PI * 1.5;
const dish = '#1F42BE', rim = '#3259DE', hole = '#0E1D63', paper = '#F7F9FF';
let waves = [], running = false, volume = 60, grip = null;

function dot(x, y, size, colour) {
  draw.fillStyle = colour;
  draw.beginPath();
  draw.arc(x, y, size, 0, Math.PI * 2);
  draw.fill();
}

function ring(middle, radius) {
  const unit = middle / 200, steps = Math.round(radius * SWEEP / (13 * unit) / 2) * 2;
  const at = (way, far = radius) => [middle + Math.cos(START + SWEEP * way) * far, middle + Math.sin(START + SWEEP * way) * far];
  for (let i = 0; i <= steps; i++) {
    const way = i / steps;
    dot(...at(way), (2.3 + 2.3 * Math.max(0, way * 2 - 1)) * unit, way * 200 <= volume ? paper : hole);
  }
  draw.strokeStyle = volume >= 100 ? paper : hole;
  draw.lineWidth = 3.4 * unit;
  draw.lineCap = 'round';
  draw.beginPath();
  draw.moveTo(...at(0.5, radius - 6 * unit));
  draw.lineTo(...at(0.5, radius + 6 * unit));
  draw.stroke();
  const [x, y] = at(volume / 200);
  dot(x, y + 2.5 * unit, 11 * unit, '#0E1D6355');
  dot(x, y, 10 * unit, paper);
  dot(x, y, 3 * unit, '#2348C7');
}

function paint(now) {
  const size = canvas.width, middle = size / 2, radius = middle * 0.77, gap = radius / (RINGS + 0.5);
  draw.clearRect(0, 0, size, size);
  const hollow = draw.createRadialGradient(middle, middle, 0, middle, middle, radius * 1.07);
  hollow.addColorStop(0, dish);
  hollow.addColorStop(0.55, dish);
  hollow.addColorStop(1, rim);
  dot(middle, middle, radius * 1.07, hollow);
  ring(middle, middle * 0.93);
  const strength = Math.min(1, 0.35 + volume / 150);
  draw.fillStyle = hole;
  draw.beginPath();
  const row = gap * Math.sqrt(3) / 2;
  for (let r = -Math.ceil(radius / row); r * row < radius; r++) {
    for (let c = -RINGS - 1; c <= RINGS + 1; c++) {
      const x = (c + (r & 1) / 2) * gap, y = r * row, away = Math.hypot(x, y) / radius;
      if (away > 1 - 0.4 / RINGS) continue;
      let swell = 0;
      for (const start of waves) {
        const front = (now - start) / TRAVEL * (1 + WIDTH * 2) - WIDTH;
        const near = 1 - Math.abs(away - front) / WIDTH;
        if (near > 0) swell = Math.max(swell, Math.sin(near * Math.PI / 2) * (1 - away * 0.45) * strength);
      }
      const rest = 0.3 - 0.11 * away, open = (rest + (0.48 - rest) * swell) * gap;
      draw.moveTo(middle + x + open, middle + y);
      draw.arc(middle + x, middle + y, open, 0, Math.PI * 2);
    }
  }
  draw.fill();
}

function frame(now) {
  waves = waves.filter(start => now - start < TRAVEL);
  paint(now);
  running = waves.length > 0;
  if (running) requestAnimationFrame(frame);
}

function ripple() {
  if (still.matches) return;
  waves.push(performance.now());
  if (!running) { running = true; requestAnimationFrame(frame); }
}

new ResizeObserver(() => {
  canvas.width = canvas.height = Math.round(canvas.clientWidth * Math.min(devicePixelRatio, 2));
  paint(performance.now());
}).observe(canvas);

// Where the pointer is, seen from the middle of the speaker.
function seen(event) {
  const box = canvas.getBoundingClientRect(), x = event.clientX - box.left - box.width / 2, y = event.clientY - box.top - box.height / 2;
  const far = Math.hypot(x, y) / (box.width / 2);
  return { angle: Math.atan2(y, x), onRing: far > 0.83 && far < 1.03 };
}

canvas.addEventListener('pointerdown', event => {
  const { angle, onRing } = seen(event);
  if (!onRing) return ripple();
  grip = { angle, volume };
  canvas.setPointerCapture(event.pointerId);
  canvas.classList.add('turning');
});
canvas.addEventListener('pointermove', event => {
  const { angle, onRing } = seen(event);
  canvas.classList.toggle('on-ring', onRing);
  if (!grip) return;
  let by = angle - grip.angle;
  if (by > Math.PI) by -= Math.PI * 2;
  if (by < -Math.PI) by += Math.PI * 2;
  grip = { angle, volume: Math.min(200, Math.max(0, grip.volume + by / SWEEP * 200)) };
  volume = Math.abs(grip.volume - 100) < 5 ? 100 : grip.volume;
  if (!running) paint(performance.now());
  if (waves.length === 0 || performance.now() - waves.at(-1) > 420) ripple();
});
for (const end of ['pointerup', 'pointercancel']) canvas.addEventListener(end, () => { grip = null; canvas.classList.remove('turning'); });
setTimeout(ripple, 350);
