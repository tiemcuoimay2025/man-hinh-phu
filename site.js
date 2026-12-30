'use strict';
const $ = s=>document.querySelector(s), all=s=>[...document.querySelectorAll(s)];
const reduce=matchMedia('(prefers-reduced-motion: reduce)').matches;
const nav=$('#links'), menu=$('.mobile');
function openMenu(on){
  nav.classList.toggle('open',on);
  menu.setAttribute('aria-expanded',on);
  menu.setAttribute('aria-label',on?'Đóng menu':'Mở menu');
}
menu.onclick=()=>openMenu(!nav.classList.contains('open'));
document.addEventListener('click',e=>{if(!menu.contains(e.target))openMenu(false)});
document.addEventListener('keydown',e=>{if(e.key==='Escape')openMenu(false)});
if(!reduce){
  const snow=$('.snow');
  for(let i=0;i<52;i++){
    const dot=document.createElement('i');
    const r=Math.random();
    dot.style.cssText='left:'+Math.random()*100+'%;--t:'+(20+r*24)+'s;--d:'+(1+r*2.5)+'px;--o:'+(0.15+r*.62)+';--blur:'+(r>.78?1:.2)+'px;--delay:-'+Math.random()*43+'s';
    snow.append(dot);
  }
}
const island=$('.island'), info=$('.island-id'), tip=$('.demo-tip'), demoBody=$('.demo-body');
function collapse(isSmall){
  island.classList.toggle('small',isSmall);
  demoBody.inert=isSmall;
  info.setAttribute('aria-label',isSmall?'Mở Notch':'Thu gọn Notch');
  tip.lastChild.textContent=isSmall?' Rê chuột hoặc chạm để mở Notch':' Bấm các biểu tượng để thử Notch';
}
info.onclick=()=>collapse(!island.classList.contains('small'));
$('#minimize').onclick=()=>{collapse(true);info.focus({preventScroll:true})};
island.addEventListener('pointerenter',e=>{if(e.pointerType==='mouse'&&island.classList.contains('small'))collapse(false)});
all('[data-panel]').forEach(btn=>btn.onclick=()=>{
  all('[data-panel]').forEach(b=>b.setAttribute('aria-pressed',b===btn));
  all('.demo-panel').forEach(p=>p.hidden=p.id!=='p-'+btn.dataset.panel);
  $('#panel-name').textContent=btn.dataset.panel==='pet'?'Thú cưng':btn.title;
});
all('[data-pet]').forEach(btn=>btn.onclick=()=>{
  all('[data-pet]').forEach(b=>b.setAttribute('aria-pressed',b===btn));
  $('.island-id img').src=btn.querySelector('img').src;
});
const two=n=>String(n).padStart(2,'0'), mins=n=>two(Math.floor(n/60))+':'+two(n%60);
let remaining=1500, deadline=0;
function updateTime(){
  const now=new Date(),time=two(now.getHours())+':'+two(now.getMinutes());
  $('time').textContent=time;
  $('#p-clock b').textContent=time+':'+two(now.getSeconds());
  $('#p-clock span').textContent=now.toLocaleDateString('vi-VN',{weekday:'long',day:'numeric',month:'long',year:'numeric'});
  if(deadline){
    remaining=Math.max(0,Math.ceil((deadline-Date.now())/1000));
    if(!remaining){deadline=0;$('#start').textContent='Bắt đầu';$('#p-timer span').textContent='Đã đến giờ nghỉ'}
  }
  $('#countdown').textContent=mins(remaining);
}
$('#start').onclick=()=>{
  if(!remaining)remaining=1500;
  deadline=deadline?0:Date.now()+remaining*1000;
  $('#start').textContent=deadline?'Tạm dừng':'Tiếp tục';
  $('#p-timer span').textContent=deadline?'Đang tập trung':'Đã tạm dừng';
  updateTime();
};
$('#reset-timer').onclick=()=>{deadline=0;remaining=1500;$('#start').textContent='Bắt đầu';$('#p-timer span').textContent='Phiên tập trung';updateTime()};
updateTime();setInterval(updateTime,1000);
const shots={
  video:['Thư viện video YouTube với ô tìm kiếm, hàng đợi và danh sách đã lưu','Bấm Tìm trên Notch hoặc nhấn Ctrl + Alt + N. Chọn Ẩn để nghe nền, chọn Dừng và đóng YouTube từ khay hệ thống để giải phóng trình phát.'],
  drop:['Notch Drop với ba cách gửi tệp','Thả tệp lên Notch rồi chọn cách gửi. Tệp chỉ bắt đầu truyền sau khi bạn chọn thiết bị và xác nhận kết nối.'],
  controls:['Trung tâm điều khiển trên Notch','Điều chỉnh âm lượng, chọn thiết bị âm thanh hoặc bật chế độ Không làm phiền ngay khi đang làm việc.'],
  clipboard:['Lịch sử sao chép và các mục đã ghim','Tìm nhanh văn bản, liên kết và ảnh trong lịch sử sao chép của Windows. Ghim tối đa 12 mục thường dùng.'],
  gemini:['Khung hỏi đáp và dịch của Gemini','Giữ Ctrl + Alt + G để hỏi hoặc yêu cầu mở bài hát trên YouTube. Bạn cũng có thể gõ lệnh và khoanh vùng màn hình để dịch.'],
  tools:['Các lựa chọn chụp ảnh và quay màn hình','Chọn màn hình, chụp một vùng hoặc quay toàn màn hình. Bạn có thể thu cả âm thanh hệ thống lẫn micrô.']
};
all('[data-shot]').forEach(b=>b.onclick=()=>{
  all('[data-shot]').forEach(el=>el.setAttribute('aria-pressed',b===el));
  const name=b.dataset.shot, img=$('#shot');
  img.src='assets/'+name+(name==='video'?'.png':'.webp');img.alt=shots[name][0];$('#description').textContent=shots[name][1];
  if(!reduce)img.animate([{opacity:.2,transform:'translateY(8px)'},{opacity:1,transform:'none'}],{duration:275,easing:'ease-out'});
});
// Short original instrumental sketches, synthesized on demand. No external player or tracking.
const songs=[
  ['Mây ngang trời','Piano',0,[48,55,59,64,67,71,74,76],[0,1,3,5,4,2,6,4,0,3,5,7,6,4,3,1]],
  ['Vườn sương','Chuông gió',73,[50,57,62,64,66,69,73,76],[0,2,5,4,7,3,5,6,1,2,4,3,5,4,3,2]],
  ['Dưới ánh trăng','Piano',212,[45,52,57,60,64,67,69,72],[0,1,2,4,5,3,6,4,0,3,1,5,4,7,6,3]]
];
[10,16,27,19,33,42,26,18,32,39,25,13,23,17,8].forEach((h,i)=>{
  const line=document.createElement('i');line.style.height=h+'px';line.style.animationDelay=-(i*.28)+'s';line.style.animationDuration=(.33+i%6*.1)+'s';$('.wave').append(line);
});
let song=0,context,bus,playing=false,offset=0,startAt=0,noteIndex=0,scheduler;
const seek=$('#seek'),play=$('#play');
function tone(n,t,duration,level){
  const freq=440*Math.pow(2,(n-69)/12);
  for(const [o,v] of [[1,1],[2,.21],[3,.058]]){
    let osc=context.createOscillator(),gain=context.createGain();
    osc.frequency.value=freq*o;
    gain.gain.setValueAtTime(.0001,t);gain.gain.exponentialRampToValueAtTime(level*v,t+.025);
    gain.gain.exponentialRampToValueAtTime(.0001,t+duration);
    osc.connect(gain).connect(bus);osc.start(t);osc.stop(t+duration+.04);
  }
}
function position(){return playing?Math.min(90,context.currentTime-startAt):offset}
function drawProgress(){
  const pos=position();seek.value=pos;seek.style.setProperty('--pos',pos/90*100+'%');
  $('#length').textContent=mins(Math.ceil(90-pos)).replace(/^0/,'');
}
function schedule(){
  const pos=position(),step=[.42,.35,.5][song];
  if(pos>=90){stopSound();offset=0;drawProgress();return}
  const notes=songs[song][3],pattern=songs[song][4];
  noteIndex=Math.max(noteIndex,Math.floor(pos/step));
  while(noteIndex*step<pos+.35){
    const t=Math.max(context.currentTime,startAt+noteIndex*step),shift=[0,-3,-5,-2][Math.floor(noteIndex/16)%4];
    tone(notes[pattern[noteIndex%16]]+shift,t,2.3,.105);
    if(noteIndex%8===0)tone(notes[0]+shift-12,t,3.4,.11);
    noteIndex++;
  }
  drawProgress();
}
function transport(){
  play.querySelector('use').setAttribute('href',playing?'#icon-pause':'#icon-play');
  play.setAttribute('aria-label',playing?'Tạm dừng nhạc':'Phát nhạc mẫu');
  island.classList.toggle('playing',playing);
}
function stopSound(){
  if(!playing)return;
  offset=position();playing=false;clearInterval(scheduler);
  const old=bus;old.gain.setTargetAtTime(0,context.currentTime,.02);setTimeout(()=>old.disconnect(),140);transport();
}
function startSound(){
  if(!window.AudioContext&&!window.webkitAudioContext){$('#genre').textContent='Trình duyệt chưa hỗ trợ âm thanh';return}
  context=context||new (window.AudioContext||window.webkitAudioContext)();context.resume();
  bus=context.createGain();bus.connect(context.destination);playing=true;
  if(offset>=90)offset=0;
  startAt=context.currentTime-offset;noteIndex=Math.ceil(offset/[.42,.35,.5][song]);
  transport();schedule();scheduler=setInterval(schedule,90);
}
play.onclick=()=>playing?stopSound():startSound();
function changeSong(dir){
  const run=playing;stopSound();offset=0;song=(song+dir+songs.length)%songs.length;
  $('#track').textContent=songs[song][0];$('#genre').textContent=songs[song][1]+' · Nhạc nghe thử';
  $('.cover').style.filter='hue-rotate('+songs[song][2]+'deg)';drawProgress();if(run)startSound();
}
$('#prev').onclick=()=>changeSong(-1);$('#next').onclick=()=>changeSong(1);
seek.oninput=()=>{const run=playing;const pos=Number(seek.value);stopSound();offset=pos;drawProgress();if(run)startSound()};
window.addEventListener('pagehide',stopSound);



// Dashboard previews use the same portrait capture for the full view and each detail.
const viewer=$('#full-dashboard'), themeButtons=all('[data-theme]'), areas=all('[data-area]');
themeButtons.forEach(btn=>btn.onclick=()=>{
  const theme=btn.dataset.theme;
  themeButtons.forEach(b=>b.setAttribute('aria-pressed',b.dataset.theme===theme));
  all('[data-board]').forEach(img=>img.src='assets/public-dashboard-'+theme+'.webp?v=1.1.11');
});
function showArea(btn){
  areas.forEach(b=>b.setAttribute('aria-pressed',b===btn));
  const crop=$('.crop'), name=btn.querySelector('b').textContent;
  crop.dataset.zone=btn.dataset.area;
  crop.querySelector('img').alt='Dashboard · '+name;
  $('#zone-label').textContent=name;
  $('#zone-description').textContent=btn.querySelector('small').textContent;
}
areas.forEach(btn=>btn.onclick=()=>{
  showArea(btn);
  if(!reduce)$('.crop').animate([{opacity:.4,transform:'translateY(6px)'},{opacity:1,transform:'none'}],{duration:230,easing:'ease-out'});
});
showArea(areas[0]);
all('[data-enlarge]').forEach(btn=>btn.onclick=()=>{
  viewer.showModal();
  viewer.scrollTop=0;
  $('.close-viewer').focus({preventScroll:true});
});
$('.close-viewer').onclick=()=>viewer.close();
viewer.addEventListener('click',e=>{
  if(e.target!==viewer)return;
  const rect=viewer.getBoundingClientRect();
  if(e.clientX<rect.left||e.clientX>rect.right||e.clientY<rect.top||e.clientY>rect.bottom)viewer.close();
});
