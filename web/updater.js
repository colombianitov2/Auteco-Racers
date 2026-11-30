'use strict';
(()=>{
  const $=selector=>document.querySelector(selector),dialog=$('#update-dialog'),open=$('#update-open'),close=$('#update-close'),check=$('#update-check'),install=$('#update-install'),status=$('#update-status');
  const downloads='https://github.com/colombianitov2/Auteco-Racers/releases/latest';
  let busy=false,installing=false,available=false,requestId=0;
  function setBusy(value){busy=value;check.disabled=value;install.disabled=value;close.disabled=installing;dialog.setAttribute('aria-busy',String(value));}
  function safeRelease(value){try{const url=new URL(value);return url.origin==='https://github.com'&&(url.pathname==='/colombianitov2/Auteco-Racers/releases/latest'||url.pathname.startsWith('/colombianitov2/Auteco-Racers/releases/tag/'))?url.href:downloads;}catch(_){return downloads;}}
  async function request(path,method='GET'){
    const response=await fetch(path,{method,headers:method==='POST'?{'Content-Type':'application/json'}:{},body:method==='POST'?'{}':undefined});
    let data;try{data=await response.json();}catch(_){throw new Error('El actualizador no respondió correctamente. Puedes volver a comprobar o abrir Descargas.');}
    if(!response.ok){const message=typeof data.message==='string'?data.message:typeof data.error==='string'?data.error:null;throw new Error(message||(response.status===404?'La actualización automática está disponible en el ejecutable de PC. Abre Descargas para obtenerlo.':'No se pudo contactar con GitHub. Revisa tu conexión y vuelve a comprobar.'));}
    return data;
  }
  async function checkUpdate(){
    if(busy)return;const id=++requestId;available=false;install.hidden=true;setBusy(true);status.textContent='Comprobando actualizaciones en GitHub…';
    try{
      const data=await request('/api/update/check');if(id!==requestId)return;
      if(typeof data.currentVersion!=='string'||!data.currentVersion.trim())throw new Error('No se pudo identificar la versión instalada. Abre Descargas para consultar las versiones.');
      $('#update-current').textContent=data.currentVersion.slice(0,60);$('#update-latest').textContent=typeof data.latestVersion==='string'&&data.latestVersion.trim()?data.latestVersion.slice(0,60):'Sin versión publicada';
      $('#update-release').href=safeRelease(data.releaseUrl);available=data.available===true&&typeof data.latestVersion==='string'&&!!data.latestVersion.trim();install.hidden=!available;
      status.textContent=typeof data.message==='string'&&data.message.trim()?data.message:(available?'Hay una versión nueva. Pulsa Descargar y actualizar para instalarla.':'Ya tienes la última versión disponible.');
    }catch(error){if(id===requestId)status.textContent=error.message||'No se pudo comprobar la actualización.';}
    finally{if(id===requestId)setBusy(false);}
  }
  open.addEventListener('click',()=>{window.PortableGame?.pause();dialog.hidden=false;close.focus();checkUpdate();});
  close.addEventListener('click',()=>{if(installing)return;requestId++;busy=false;dialog.hidden=true;setBusy(false);open.focus();});
  check.addEventListener('click',checkUpdate);
  install.addEventListener('click',async()=>{
    if(busy||!available)return;installing=true;setBusy(true);status.textContent='Descargando y verificando la actualización… El juego se reiniciará al terminar.';
    try{const data=await request('/api/update/install','POST');if(data.restarting!==true)throw new Error('La actualización no se pudo iniciar. Vuelve a comprobar e inténtalo otra vez.');status.textContent='Actualización preparada. Reiniciando el juego…';}
    catch(error){installing=false;available=false;install.hidden=true;status.textContent=error.message||'No se pudo descargar la actualización.';setBusy(false);}
  });
  document.addEventListener('keydown',event=>{
    if(dialog.hidden)return;
    if(event.key==='Escape'){event.preventDefault();event.stopImmediatePropagation();if(!installing)close.click();return;}
    if(event.key==='Tab'){
      const focusable=[$('#update-release'),close,check,install].filter(el=>!el.hidden&&!el.disabled),first=focusable[0],last=focusable[focusable.length-1];
      if(!focusable.includes(document.activeElement)){event.preventDefault();(event.shiftKey?last:first).focus();}else if(event.shiftKey&&document.activeElement===first){event.preventDefault();last.focus();}else if(!event.shiftKey&&document.activeElement===last){event.preventDefault();first.focus();}
    }
  },true);
})();
