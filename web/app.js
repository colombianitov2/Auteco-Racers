'use strict';
(()=>{
  const $=s=>document.querySelector(s),motos=[
    {id:'moto2',terrain:2,name:'VICTORY ADVANCE X1',short:'ADVANCE X1',description:'Ágil y liviana para las calles de la ciudad. Un clásico sobre dos ruedas.'},
    {id:'moto1',terrain:1,name:'VICTORY MRX ARIZONA FOX',short:'MRX FOX',description:'Espíritu aventurero, lista para llevarte más lejos. Tu próxima ruta empieza aquí.'},
    {id:'moto3',terrain:3,name:'VICTORY NEW LIFE',short:'NEW LIFE',description:'Conducción cómoda y estilo urbano. Disfruta cada tramo del recorrido.'},
    {id:'moto4',terrain:4,name:'VICTORY NITRO 125',short:'NITRO 125',description:'Diseño deportivo para moverte con actitud. Pon a prueba tus reflejos.'},
    {id:'moto5',terrain:5,name:'VICTORY SWITCH 125 TK',short:'SWITCH TK',description:'Tu compañera para cambiar de rumbo. Encuentra tu ritmo y domina la carretera.'}
  ],storageKey='auteco-racers-portable-v2';
  let scores=[],settings={name:'Jugador',selected:'moto2'},selected=motos[0],mode='loading',lastRecord=null,offline=false;
  const validRecord=r=>r&&Number.isInteger(r.score)&&r.score>=0&&r.score<=9999&&Number.isFinite(r.elapsedMs)&&r.elapsedMs>=0&&typeof r.name==='string'&&typeof r.bike==='string'&&typeof r.date==='string'&&Number.isFinite(Date.parse(r.date));
  const normalize=list=>(Array.isArray(list)?list:[]).filter(validRecord).slice(-1000);
  function localLoad(){try{const data=JSON.parse(localStorage.getItem(storageKey)||'null');return data&&typeof data==='object'?data:{};}catch(_){return{};}}
  async function request(path,body){const response=await fetch(path,{method:body?'POST':'GET',headers:body?{'Content-Type':'application/json'}:{},body:body?JSON.stringify(body):undefined});if(!response.ok){const error=new Error('storage_'+response.status);error.status=response.status;throw error;}return response.json();}
  function writeFallback(){try{localStorage.setItem(storageKey,JSON.stringify({scores,settings}));$('#storage-message').textContent='';return true;}catch(_){$('#storage-message').textContent='No se pudo guardar en este equipo.';return false;}}
  async function saveSettings(){if(offline)return writeFallback();try{await request('/api/settings',settings);$('#storage-message').textContent='';return true;}catch(_){$('#storage-message').textContent='No se pudieron guardar tus preferencias.';return false;}}
  function show(next){mode=next;for(const page of ['selection','game','results'])$('#'+page).hidden=page!==next;$('#ranking-open').hidden=next==='game';}
  function select(choice){selected=choice;settings.selected=choice.id;$('#moto-preview').src=`img/terreno${choice.terrain}/preview.png`;$('#moto-preview').alt=choice.name;$('#moto-title').textContent=choice.name;$('#moto-description').textContent=choice.description;for(const el of document.querySelectorAll('.moto-option')){const active=el.dataset.moto===choice.id;el.classList.toggle('selected',active);el.setAttribute('aria-pressed',String(active));}}
  for(const choice of motos){const button=document.createElement('button');button.className='moto-option';button.type='button';button.dataset.moto=choice.id;button.setAttribute('aria-label',choice.name);const image=document.createElement('img');image.src=`img/terreno${choice.terrain}/thumb-select.png`;image.alt='';image.draggable=false;const label=document.createElement('span');label.textContent=choice.short;button.append(image,label);button.addEventListener('click',()=>{select(choice);saveSettings();});$('#moto-options').append(button);}
  function sorted(){return[...scores].sort((a,b)=>b.score-a.score||a.elapsedMs-b.elapsedMs||a.date.localeCompare(b.date));}
  function ranking(record){
    const list=sorted();lastRecord=record||lastRecord;$('#result-caption').textContent=record?'ÚLTIMA CARRERA':'MEJOR CARRERA';const summary=record||list[0];$('#result-score').textContent=summary?.score??0;$('#result-time').textContent=PortableGame.time((summary?.elapsedMs??0)/1000);$('#result-name').textContent=summary?.name??settings.name;
    $('#ranking-list').replaceChildren();for(const [index,item]of list.slice(0,20).entries()){
      const row=document.createElement('div');row.className='ranking-item';const position=document.createElement('span');position.textContent=String(index+1);const person=document.createElement('span');person.textContent=item.name;const detail=document.createElement('small');const bike=motos.find(m=>m.id===item.bike);detail.textContent=`${bike?.short||item.bike} · ${new Date(item.date).toLocaleDateString('es-CO')}`;person.append(detail);const clock=document.createElement('span');clock.textContent=PortableGame.time(item.elapsedMs/1000);const score=document.createElement('span');score.textContent=String(item.score);row.append(position,person,clock,score);$('#ranking-list').append(row);
    }
    if(!list.length){const empty=document.createElement('p');empty.className='ranking-empty';empty.textContent='Tu primera carrera está por comenzar.';$('#ranking-list').append(empty);}
    $('#ranking-note').textContent=`MEJORES 20 · ${scores.length} PARTIDAS GUARDADAS EN ESTE EQUIPO`;show('results');
  }
  async function recordResult(result){
    const date=new Date().toISOString();const record={...result,id:`${date}-${Math.random().toString(36).slice(2,10)}`,name:settings.name,date};let saved=true;
    if(offline){scores.push(record);scores=scores.slice(-1000);saved=writeFallback();}
    else{try{const data=await request('/api/scores',record);scores=normalize(Array.isArray(data)?data:data.scores);$('#storage-message').textContent='';}catch(_){scores.push(record);scores=scores.slice(-1000);saved=false;$('#storage-message').textContent='Error al guardar la carrera.';}}
    ranking(record);if(!saved)$('#ranking-note').textContent='ESTE RESULTADO SÓLO ESTÁ DISPONIBLE DURANTE ESTA SESIÓN.';
  }
  function instructions(){$('#instructions').hidden=false;$('#play').focus();}
  $('#continue').addEventListener('click',instructions);$('#instructions-close').addEventListener('click',()=>{$('#instructions').hidden=true;$('#continue').focus();});
  $('#play').addEventListener('click',()=>{$('#instructions').hidden=true;show('game');$('#hud-name').textContent=selected.name;$('#hud-moto').src=`img/terreno${selected.terrain}/hud.png`;$('#hud-moto').alt=selected.name;PortableGame.start(selected,recordResult);});
  function garage(){PortableGame.stop();show('selection');$('#continue').focus();}
  $('#retry').addEventListener('click',()=>{garage();instructions();});$('#garage').addEventListener('click',garage);$('#abandon').addEventListener('click',garage);$('#ranking-open').addEventListener('click',()=>ranking(null));
  $('#name-open').addEventListener('click',()=>{$('#player-name').value=settings.name;$('#name-dialog').hidden=false;$('#player-name').focus();$('#player-name').select();});$('#name-close').addEventListener('click',()=>{$('#name-dialog').hidden=true;$('#name-open').focus();});
  $('#name-form').addEventListener('submit',event=>{event.preventDefault();settings.name=$('#player-name').value.trim().slice(0,30)||'Jugador';saveSettings();$('#name-dialog').hidden=true;$('#name-open').textContent=settings.name.toUpperCase();});
  document.addEventListener('keydown',event=>{if(event.key==='F11'){event.preventDefault();const task=document.fullscreenElement?document.exitFullscreen():document.documentElement.requestFullscreen();task.catch(()=>{$('#storage-message').textContent='No se pudo activar pantalla completa.';});return;}if(event.key!=='Escape')return;if(!$('#name-dialog').hidden){$('#name-dialog').hidden=true;$('#name-open').focus();}else if(!$('#instructions').hidden){$('#instructions').hidden=true;$('#continue').focus();}});
  async function load(){
    $('#continue').disabled=true;
    try{const data=await request('/api/scores');scores=normalize(Array.isArray(data)?data:data.scores);if(typeof data.warning==='string'&&data.warning)$('#storage-message').textContent=data.warning;if(data.settings&&typeof data.settings==='object'){settings.name=typeof data.settings.name==='string'?data.settings.name.trim().slice(0,30)||'Jugador':'Jugador';settings.selected=motos.some(m=>m.id===data.settings.selected)?data.settings.selected:'moto2';}}
    catch(error){if(error.status===404||error.status===405){offline=true;const data=localLoad();scores=normalize(data.scores);if(typeof data.settings?.name==='string')settings.name=data.settings.name.trim().slice(0,30)||'Jugador';if(motos.some(m=>m.id===data.settings?.selected))settings.selected=data.settings.selected;}else{$('#storage-message').textContent='No se pudo leer el archivo de puntajes. Las carreras no guardadas se indicarán al terminar.';}}
    select(motos.find(m=>m.id===settings.selected)||motos[0]);$('#name-open').textContent=settings.name.toUpperCase();$('#continue').disabled=false;show('selection');
  }
  load();
})();
