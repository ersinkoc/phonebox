/* PhoneBox on the local network. All power actions require a fresh paired session. */
export function installPowerMenu(api, headers) {
  const launcher = document.createElement('button');
  launcher.id = 'pbPower';
  launcher.type = 'button';
  launcher.setAttribute('aria-label','Device power');
  launcher.innerHTML = '<svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round"><path d="M12 2v10M6.8 5.4a9 9 0 1 0 10.4 0"/></svg>';
  const dialog = document.createElement('dialog');
  dialog.id = 'pbPowerSheet';
  dialog.setAttribute('aria-labelledby','pbPowerTitle');
  dialog.innerHTML = `<header><img src="icon-180.png" width="40" height="40" alt=""><h2 id="pbPowerTitle">Device power</h2><button aria-label="Close" class="close">×</button></header>
    <div class="targets" role="group" aria-label="Devices">
      <button data-device="pc">Windows PC</button><button data-device="phone">Mi MIX 2S</button><button data-device="both">Both</button>
    </div>
    <p role="status"></p>
    <section class="actions"><button data-command="wake">Open screen</button><button data-command="lock">Lock screen</button><button data-command="off">Shut down</button></section>
    <section class="verify" hidden><button class="cancel">Cancel</button><button class="execute" disabled>Confirm</button></section>`;
  document.body.append(launcher,dialog);
  const find = s => dialog.querySelector(s);
  const status = find('p'), actions = find('.actions'), verify = find('.verify'), execute = find('.execute');
  const names = {pc:'Windows PC',phone:'Mi MIX 2S',both:'both devices'};
  let device='pc', pending=null, generation=0, timer, busy=false;
  function reset(message) {
    clearInterval(timer); generation++; pending=null;
    verify.hidden=true; actions.hidden=false; execute.disabled=true;
    for (const b of dialog.querySelectorAll('button[data-device],button[data-command]')) {
      b.disabled=false;
      if (b.dataset.device) b.setAttribute('aria-pressed',String(device===b.dataset.device));
    }
    status.textContent=message || (device==='pc' ? 'Choose an action for this computer.' : 'The Mi MIX 2S needs USB. Screen sleep follows the phone’s lock settings.');
  }
  for (const type of ['pointerdown','touchstart','click']) {
    for (const el of [launcher,dialog]) el.addEventListener(type,e=>e.stopPropagation());
  }
  launcher.onclick=()=>{ if(!busy){device='pc';reset();dialog.showModal();} };
  dialog.onclose=()=>reset();
  find('.close').onclick=()=>dialog.close();
  find('.cancel').onclick=()=>reset();
  for (const button of dialog.querySelectorAll('[data-device]')) button.onclick=()=>{device=button.dataset.device;reset();};
  async function send(step, action, target, token) {
    const controller=new AbortController(), timeout=setTimeout(()=>controller.abort(),12000);
    try {
      const res=await fetch(api+'/browser/device-power?'+new URLSearchParams({step,action,target}),{
        method:'POST', credentials:'same-origin', cache:'no-store',signal:controller.signal,
        headers:{...headers,...(token?{'X-Power-Confirm':token}:{})}
      });
      const data=await res.json().catch(()=>({}));
      if(!res.ok) throw new Error(data.error || (res.status===401?'Pair this browser again.':'Device controls unavailable.'));
      return data;
    } finally {clearTimeout(timeout);}
  }
  for (const button of dialog.querySelectorAll('[data-command]')) button.onclick=async()=>{
    const action=button.dataset.command, target=device, id=++generation, off=action==='off', wake=action==='wake';
    for(const b of dialog.querySelectorAll('button[data-device],button[data-command]')) b.disabled=true;
    status.textContent=wake?'Waking '+names[target]+'…':'Checking connection…';
    try {
      const {token}=await send('prepare',action,target);
      if (id!==generation || !dialog.open) return;
      if(!token) throw new Error('Pair this browser again.');
      if (wake) {
        busy=true;
        try {
          await send('confirm',action,target,token);
          reset('Opened screen on '+names[target]+'.');
        } finally { busy=false; }
        return;
      }
      pending={token,action,target}; actions.hidden=true;verify.hidden=false;
      status.textContent=(off?'Shut down ':'Lock ')+names[target]+'?'+
        (off && target!=='pc'?' The power button is broken. Plugging in may not start the phone. Scheduled startup is 7 AM.':'')+
        (off && target!=='phone'?' Save your work. PhoneBox will go offline.':'');
      execute.classList.toggle('danger',off);
      const ready=Date.now()+(off?4000:0);
      function tick(){
        const seconds=Math.ceil((ready-Date.now())/1000);
        execute.disabled=seconds>0;
        execute.textContent=seconds>0?'Wait '+seconds+'s':off?'Shut down':'Lock now';
      }
      tick();timer=setInterval(tick,250);find('.cancel').focus();
    } catch(e){if(id===generation) reset(e.message);}
  };
  execute.onclick=async()=>{
    if(!pending||busy||execute.disabled)return;
    const {action,target,token}=pending;
    busy=true;pending=null;clearInterval(timer);execute.disabled=true;find('.cancel').disabled=true;
    status.textContent='Sending command…';
    try {
      await send('confirm',action,target,token);
      reset('Command sent to '+names[target]+'.');
    } catch(e){reset(e.name==='AbortError'||e instanceof TypeError?'Connection closed. Check the devices before retrying.':e.message);}
    finally {busy=false;find('.cancel').disabled=false;}
  };
  document.addEventListener('visibilitychange',()=>{if(document.hidden && dialog.open)dialog.close();});
}
