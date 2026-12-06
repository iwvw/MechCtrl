namespace MechCtrl.EcProbe.Services.Api;

internal static class ApiDashboard
{
    public static string Html(int port) => Page;

    private const string Page = """
<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>MechCtrl 控制台</title>
<style>
:root { color-scheme: dark; --bg:#101418; --card:#1a2029; --line:#2a333f; --fg:#e8edf2; --muted:#8b98a8; --accent:#4cc2ff; --ok:#3fb950; --warn:#d29922; --err:#f85149; }
* { box-sizing: border-box; }
body { margin:0; font:14px/1.5 "Segoe UI",system-ui,sans-serif; background:var(--bg); color:var(--fg); }
header { display:flex; flex-wrap:wrap; gap:10px; align-items:center; padding:14px 18px; border-bottom:1px solid var(--line); position:sticky; top:0; background:rgba(16,20,24,.92); backdrop-filter:blur(6px); }
header h1 { font-size:16px; margin:0 12px 0 0; }
.dot { width:9px; height:9px; border-radius:50%; background:var(--err); display:inline-block; }
.dot.on { background:var(--ok); }
.grow { flex:1; }
input,select,button { font:inherit; color:var(--fg); background:#131922; border:1px solid var(--line); border-radius:6px; padding:6px 10px; }
button { cursor:pointer; }
button:hover { border-color:var(--accent); }
button.active { background:var(--accent); color:#04121c; border-color:var(--accent); font-weight:600; }
main { display:grid; grid-template-columns:repeat(auto-fill,minmax(320px,1fr)); gap:14px; padding:16px; }
.card { background:var(--card); border:1px solid var(--line); border-radius:10px; padding:14px; }
.card h2 { font-size:13px; margin:0 0 10px; color:var(--muted); font-weight:600; letter-spacing:.4px; }
.grid { display:grid; grid-template-columns:1fr 1fr; gap:8px 14px; }
.metric { display:flex; justify-content:space-between; gap:8px; padding:3px 0; border-bottom:1px dashed rgba(255,255,255,.05); }
.metric b { font-weight:600; }
.row { display:flex; flex-wrap:wrap; gap:8px; align-items:center; }
.slider { width:100%; }
.palette { display:flex; gap:6px; flex-wrap:wrap; }
.swatch { width:26px; height:26px; border-radius:6px; border:2px solid transparent; cursor:pointer; }
.swatch.sel { border-color:#fff; }
.preset { display:flex; justify-content:space-between; align-items:center; padding:6px 0; border-bottom:1px solid var(--line); }
.muted { color:var(--muted); }
.err { color:var(--err); }
.toast { position:fixed; bottom:16px; left:50%; transform:translateX(-50%); background:#1f2937; border:1px solid var(--line); padding:10px 16px; border-radius:8px; opacity:0; transition:opacity .2s; pointer-events:none; max-width:80vw; }
.toast.show { opacity:1; }
</style>
</head>
<body>
<header>
  <h1>MechCtrl 控制台</h1>
  <span class="dot" id="dot"></span><span id="conn" class="muted">未连接</span>
  <span class="grow"></span>
  <input id="token" type="password" placeholder="API 令牌" style="width:220px">
  <button id="save">保存并连接</button>
</header>
<main>
  <section class="card">
    <h2>实时遥测</h2>
    <div class="grid" id="telemetry"><span class="muted">等待数据…</span></div>
  </section>
  <section class="card">
    <h2>功耗模式</h2>
    <div class="row" id="modes">
      <button data-mode="office">办公</button>
      <button data-mode="balance">平衡</button>
      <button data-mode="turbo">狂暴</button>
      <button data-mode="custom">自定义</button>
    </div>
    <h2 style="margin-top:14px">快捷开关</h2>
    <div class="row">
      <button id="fan">强冷</button>
      <button id="turbo">睿频</button>
      <button id="touchpad">触控板</button>
    </div>
    <div class="row" style="margin-top:10px">
      <button data-window="open">主界面</button>
      <button data-window="togglePanel">迷你面板</button>
      <button data-window="hide">隐藏到托盘</button>
    </div>
  </section>
  <section class="card">
    <h2>键盘背光</h2>
    <div class="row"><label class="muted">亮度</label><input id="blLevel" class="slider" type="range" min="0" max="4" step="1" value="2"></div>
    <div class="palette" id="palette" style="margin-top:10px"></div>
    <div class="row" style="margin-top:10px"><button id="blApply">应用背光</button><button id="blOff">关闭背光</button><span class="muted" id="blInfo"></span></div>
  </section>
  <section class="card">
    <h2>电池充电阈值</h2>
    <div class="row"><select id="battSel"><option value="100">长效 100%</option><option value="80">日常 80%</option><option value="60">长寿 60%</option></select><button id="battApply">应用</button><button id="battRestore">恢复满充</button></div>
    <div class="muted" id="battInfo" style="margin-top:8px"></div>
  </section>
  <section class="card">
    <h2>GPU 动态加速 / 超频</h2>
    <div class="row"><label class="muted">DB 功率 W</label><input id="dbWatts" type="number" min="5" max="25" value="25" style="width:80px"><button id="dbApply">应用</button><button id="dbOff">关闭 DB</button></div>
    <div class="row" style="margin-top:8px"><label class="muted">核心 MHz</label><input id="ocCore" type="number" value="0" style="width:90px"><label class="muted">显存 MHz</label><input id="ocMem" type="number" value="0" style="width:90px"><button id="ocApply">应用超频</button></div>
    <div class="muted" id="gpuInfo" style="margin-top:8px"></div>
  </section>
  <section class="card">
    <h2>自定义预设</h2>
    <div id="presets" class="muted">加载中…</div>
  </section>
</main>
<div class="toast" id="toast"></div>
<script>
const $ = (id) => document.getElementById(id);
let ws = null;
let state = null;

function token() { return localStorage.getItem('mechctrl_token') || ''; }

function toast(text, ok) {
  const t = $('toast');
  t.textContent = text;
  t.style.borderColor = ok ? 'var(--ok)' : 'var(--err)';
  t.classList.add('show');
  clearTimeout(t._timer);
  t._timer = setTimeout(() => t.classList.remove('show'), 2600);
}

async function api(path, body, method) {
  const opts = { method: method || (body ? 'POST' : 'GET'), headers: {} };
  if (body) { opts.headers['Content-Type'] = 'application/json'; opts.body = JSON.stringify(body); }
  if (token()) opts.headers['Authorization'] = 'Bearer ' + token();
  const res = await fetch('/api/v1' + path, opts);
  const text = await res.text();
  let data = {};
  try { data = text ? JSON.parse(text) : {}; } catch (e) { data = { raw: text }; }
  if (!res.ok) { throw new Error(data.error || (res.status + ' ' + res.statusText)); }
  return data;
}

function connect() {
  if (ws) { try { ws.close(); } catch (e) {} }
  const scheme = location.protocol === 'https:' ? 'wss://' : 'ws://';
  ws = new WebSocket(scheme + location.host + '/api/v1/ws?token=' + encodeURIComponent(token()));
  ws.onopen = () => { $('dot').classList.add('on'); $('conn').textContent = '已连接'; };
  ws.onclose = () => { $('dot').classList.remove('on'); $('conn').textContent = '已断开，重试中…'; setTimeout(connect, 3000); };
  ws.onerror = () => {};
  ws.onmessage = (ev) => {
    let msg; try { msg = JSON.parse(ev.data); } catch (e) { return; }
    if (msg.type === 'state') { state = msg.data; render(); }
    else if (msg.type === 'ack' && !msg.ok) { toast('失败: ' + (msg.data && msg.data.error || msg.error || ''), false); }
  };
}

function fmt(v, unit, digits) {
  if (v === null || v === undefined || v === '') return '--';
  const n = Number(v);
  if (!isFinite(n)) return '--';
  return (digits ? n.toFixed(digits) : n) + (unit || '');
}

function metric(label, value) {
  return '<div class="metric"><span class="muted">' + label + '</span><b>' + value + '</b></div>';
}

function render() {
  if (!state) return;
  const t = state.telemetry || {};
  const c = state.control || {};
  const cpu = t.cpu || {};
  const gpu = t.gpu || null;
  const batt = c.battery || {};

  $('telemetry').innerHTML =
    metric('模式', t.modeName || '--') +
    metric('CPU 温度', fmt(cpu.celsius, ' °C', 0)) +
    metric('CPU 占用', fmt(cpu.usageSmoothed, ' %', 0)) +
    metric('CPU 频率', fmt(cpu.currentMhz, ' MHz', 0)) +
    metric('CPU 功耗', fmt(cpu.powerWatts, ' W', 0)) +
    metric('CPU 风扇', fmt(t.cpuFanRpm, ' rpm')) +
    metric('GPU 温度', gpu ? fmt(gpu.temperatureC, ' °C') : '--') +
    metric('GPU 占用', gpu ? fmt(gpu.utilizationPercent, ' %') : '--') +
    metric('GPU 功耗', gpu ? fmt(gpu.powerWatts, ' W', 0) : '--') +
    metric('GPU 风扇', fmt(t.gpuFanRpm, ' rpm')) +
    metric('电池', fmt(batt.chargePercent, ' %') + (t.acOnline ? ' (AC)' : '')) +
    metric('充电', batt.charging ? '充电中' : '未充电');

  document.querySelectorAll('#modes button').forEach(b =>
    b.classList.toggle('active', b.dataset.mode === c.mode));
  $('fan').classList.toggle('active', !!c.fanBoost);
  $('turbo').classList.toggle('active', c.turbo === true);
  $('touchpad').classList.toggle('active', c.touchpad === true);

  if ($('blLevel') !== document.activeElement) $('blLevel').value = (c.backlight && c.backlight.level) || 0;
  $('blInfo').textContent = c.backlight ? ('当前 ' + (c.backlight.enabled ? c.backlight.level + ' 档' : '关闭')) : '';
  $('battInfo').textContent = batt.modeDescription ? (batt.modeDescription + (batt.limitEnforced ? ' · 已生效' : '')) : '';
  if (c.gpuPower) $('gpuInfo').textContent = 'DB ' + (c.gpuPower.enabled ? c.gpuPower.watts + 'W' : '关闭') +
    (c.gpuOffsets ? ' · 偏移 核心 ' + c.gpuOffsets.coreMhz + ' / 显存 ' + c.gpuOffsets.memoryMhz + ' MHz' : '');
}

async function loadPresets() {
  try {
    const list = await api('/presets');
    const el = $('presets');
    el.innerHTML = '';
    list.forEach(p => {
      const div = document.createElement('div');
      div.className = 'preset';
      div.innerHTML = '<div><b>' + p.name + '</b> <span class="muted">' + p.key + (p.isBuiltin ? ' · 内置' : '') + '</span><br><span class="muted" style="font-size:12px">PL ' + p.pl1 + '/' + p.pl2 + '/' + p.pl4 + 'W · TCC ' + p.tcc + '° · DB ' + (p.gpuDbEnabled ? p.gpuDbWatts + 'W' : '关') + '</span></div>';
      const btn = document.createElement('button');
      btn.textContent = '应用';
      btn.onclick = () => apply('/presets/apply', { key: p.key }, '已应用 ' + p.name);
      div.appendChild(btn);
      el.appendChild(div);
    });
  } catch (e) { $('presets').textContent = '加载失败: ' + e.message; }
}

async function apply(path, body, okText) {
  try { const r = await api(path, body); toast(okText || '成功', true); return r; }
  catch (e) { toast('失败: ' + e.message, false); }
}

document.querySelectorAll('#modes button').forEach(b =>
  b.onclick = () => apply('/mode', { mode: b.dataset.mode }, '已切换: ' + b.textContent));
$('fan').onclick = () => apply('/fan-boost', { enabled: !(state && state.control && state.control.fanBoost) }, '强冷已切换');
$('turbo').onclick = () => apply('/turbo', { enabled: !(state && state.control && state.control.turbo) }, '睿频已切换');
$('touchpad').onclick = () => apply('/touchpad', { enabled: !(state && state.control && state.control.touchpad) }, '触控板已切换');

document.querySelectorAll('[data-window]').forEach(b =>
  b.onclick = () => apply('/window', { action: b.dataset.window }, '窗口指令已发送'));

const colors = [[255,0,0],[0,255,0],[0,0,255],[255,255,0],[0,255,255],[255,0,255],[255,255,255]];
let picked = [255,255,255];
colors.forEach(rgb => {
  const s = document.createElement('div');
  s.className = 'swatch';
  s.style.background = 'rgb(' + rgb.join(',') + ')';
  s.onclick = () => { picked = rgb; document.querySelectorAll('.swatch').forEach(x => x.classList.remove('sel')); s.classList.add('sel'); };
  $('palette').appendChild(s);
});
$('palette').firstChild.classList.add('sel');
$('blApply').onclick = () => apply('/backlight', { enabled: true, level: Number($('blLevel').value) || 1, red: picked[0], green: picked[1], blue: picked[2] }, '背光已应用');
$('blOff').onclick = () => apply('/backlight', { enabled: false, level: 0 }, '背光已关闭');

$('battApply').onclick = () => apply('/battery-limit', { limit: Number($('battSel').value), platformOverride: true }, '阈值已下发');
$('battRestore').onclick = () => apply('/battery-limit', { restore: true }, '已恢复满充');

$('dbApply').onclick = () => apply('/gpu-power', { enabled: true, watts: Number($('dbWatts').value) }, 'Dynamic Boost 已下发');
$('dbOff').onclick = () => apply('/gpu-power', { enabled: false }, 'Dynamic Boost 已关闭');
$('ocApply').onclick = () => apply('/gpu-offsets', { coreMhz: Number($('ocCore').value), memoryMhz: Number($('ocMem').value) }, 'GPU 超频已下发');

$('save').onclick = () => {
  localStorage.setItem('mechctrl_token', $('token').value.trim());
  connect();
  loadPresets();
};

$('token').value = token();
connect();
loadPresets();
</script>
</body>
</html>
""";
}
