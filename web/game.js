'use strict';
window.PortableGame=(()=>{
  const $=s=>document.querySelector(s),canvas=$('#road'),ctx=canvas.getContext('2d'),C=window.RacerCore,inputs={left:false,right:false};
  let game=null,phase='stopped',pausedPhase='playing',frame=0,last=0,countdown=0,moto=null,finishCallback=()=>{},runToken=0;
  const assets=new Map();
  function image(path){if(!assets.has(path)){const img=new Image();img.src=path;assets.set(path,img);}return assets.get(path);}
  function drawImage(path,x,y,w,h){const img=image(path);if(img.complete&&img.naturalWidth){ctx.drawImage(img,x,y,w,h);return true;}return false;}
  for(let terrain=1;terrain<=5;terrain++)for(const file of ['carretera.png','player.png','obstaculo.png','objetoAcera1.png','objetoAcera2.png'])image(`img/terreno${terrain}/${file}`);
  function clearInputs(){inputs.left=inputs.right=false;$('#left').classList.remove('is-held');$('#right').classList.remove('is-held');}
  function render(){
    if(!game||!moto)return;const terrain=`img/terreno${moto.terrain}`,distance=game.distance;
    ctx.clearRect(0,0,300,C.HEIGHT);ctx.fillStyle='#566b42';ctx.fillRect(0,0,300,C.HEIGHT);drawImage(terrain+'/carretera.png',0,0,300,C.HEIGHT);
    ctx.fillStyle='#374247';ctx.fillRect(54,0,C.WIDTH,C.HEIGHT);ctx.fillStyle='#1b2528';ctx.fillRect(50,0,4,C.HEIGHT);ctx.fillRect(246,0,4,C.HEIGHT);
    const offset=distance%145;ctx.fillStyle='#dce2d8';for(let y=-145+offset;y<C.HEIGHT;y+=145){ctx.fillRect(54+62,y,3,65);ctx.fillRect(54+126,y,3,65);}
    // Sidewalk decoration is drawn from the original sprites. Solid kerbs
    // remain visible on terrains whose original sidewalk bitmap was absent.
    ctx.fillStyle='#9b927b';for(let y=-40+(distance%40);y<C.HEIGHT;y+=40){ctx.fillRect(43,y,7,28);ctx.fillRect(250,y,7,28);}
    for(let y=-175+distance%175;y<C.HEIGHT;y+=175){drawImage(terrain+'/objetoAcera1.png',3,y,38,110);drawImage(terrain+'/objetoAcera2.png',260,y+50,38,110);}
    for(const o of game.obstacles){if(!drawImage(terrain+'/obstaculo.png',54+o.x-2,o.y,64,19)){ctx.fillStyle='#f29433';ctx.fillRect(54+o.x,o.y,o.w,o.h);}}
    if(!drawImage(terrain+'/player.png',54+game.x,C.PLAYER_Y,63,94)){ctx.fillStyle='#00ceff';ctx.fillRect(54+game.x+10,C.PLAYER_Y,43,94);}
    $('#score').textContent=String(game.score);$('#clock').textContent=time(game.elapsed);$('#speed').textContent=Math.round(game.speed).toLocaleString('es-CO');$('#rate').textContent=game.rate.toFixed(1);
  }
  function time(seconds){const n=Math.max(0,Math.floor(seconds));return`${String(Math.floor(n/60)).padStart(2,'0')}:${String(n%60).padStart(2,'0')}`;}
  function tick(now){
    if(phase==='stopped'||phase==='paused')return;const delta=last?Math.max(0,(now-last)/1000):0;last=now;
    if(delta>.25){pause();return;}
    if(phase==='countdown'){countdown-=delta;$('#countdown-text').textContent=String(Math.max(1,Math.ceil(countdown)));if(countdown<=0){phase='playing';$('#countdown').hidden=true;}}
    else if(phase==='playing'){
      game.update(delta,inputs);render();if(!game.running){phase='stopped';clearInputs();finishCallback({...game.result(),bike:moto.id});return;}
    }
    frame=requestAnimationFrame(tick);
  }
  function start(choice,onFinish){stop();runToken++;moto=choice;finishCallback=onFinish;game=new C.Game();phase='countdown';countdown=3;last=0;$('#countdown-text').textContent='3';$('#countdown').hidden=false;$('#paused').hidden=true;render();frame=requestAnimationFrame(tick);}
  function stop(){cancelAnimationFrame(frame);runToken++;phase='stopped';game=null;clearInputs();$('#countdown').hidden=true;$('#paused').hidden=true;}
  function pause(){clearInputs();if(!['playing','countdown'].includes(phase))return;pausedPhase=phase;phase='paused';game?.pause();cancelAnimationFrame(frame);$('#paused').hidden=false;$('#countdown').hidden=true;}
  function resume(){if(phase!=='paused')return;phase=pausedPhase;game?.resume();last=0;$('#paused').hidden=true;$('#countdown').hidden=phase!=='countdown';frame=requestAnimationFrame(tick);}
  function togglePause(){if(phase==='paused')resume();else pause();}
  for(const [id,key] of [['left','left'],['right','right']]){
    const el=$('#'+id);el.addEventListener('pointerdown',event=>{if(phase!=='playing')return;event.preventDefault();inputs[key]=true;el.classList.add('is-held');el.setPointerCapture(event.pointerId);});
    for(const type of ['pointerup','pointercancel','lostpointercapture'])el.addEventListener(type,()=>{inputs[key]=false;el.classList.remove('is-held');});
    el.addEventListener('contextmenu',event=>event.preventDefault());
  }
  document.addEventListener('keydown',event=>{
    if(event.target instanceof HTMLInputElement||event.target instanceof HTMLTextAreaElement)return;
    const key=event.key.toLowerCase();if(['arrowleft','a','arrowright','d'].includes(key)&&phase==='playing'){event.preventDefault();inputs[key==='arrowleft'||key==='a'?'left':'right']=true;}
    if((key===' '||key==='escape')&&phase!=='stopped'){event.preventDefault();if(!event.repeat)togglePause();}
  });
  document.addEventListener('keyup',event=>{const key=event.key.toLowerCase();if(key==='arrowleft'||key==='a')inputs.left=false;if(key==='arrowright'||key==='d')inputs.right=false;});
  window.addEventListener('blur',pause);document.addEventListener('visibilitychange',()=>{if(document.hidden)pause();});$('#pause').addEventListener('click',togglePause);$('#resume').addEventListener('click',resume);
  return{start,stop,pause,resume,time};
})();
