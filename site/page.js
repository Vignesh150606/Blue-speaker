// On an Android phone, offer the Android download first and leave out the code that opens this page on a phone.
if (/Android/i.test(navigator.userAgent)) document.documentElement.classList.add('phone');

// The loudspeaker: rings of holes that swell as a wave passes, once on arrival and again on each click.
const canvas = document.getElementById('speaker');
const draw = canvas.getContext('2d');
const still = matchMedia('(prefers-reduced-motion: reduce)');
const RINGS = 17, TRAVEL = 1500, WIDTH = 0.2;
let waves = [], running = false;

function paint(now) {
  const size = canvas.width, radius = size / 2, gap = radius / (RINGS + 0.5);
  draw.clearRect(0, 0, size, size);
  draw.fillStyle = '#0E1D63';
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
        if (near > 0) swell = Math.max(swell, Math.sin(near * Math.PI / 2) * (1 - away * 0.45));
      }
      const rest = 0.34 - 0.13 * away, hole = (rest + (0.48 - rest) * swell) * gap;
      draw.moveTo(radius + x + hole, radius + y);
      draw.arc(radius + x, radius + y, hole, 0, Math.PI * 2);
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

canvas.addEventListener('pointerdown', ripple);
setTimeout(ripple, 350);
