'use strict';
// Ключ виджета публичный. Секрет Siteverify остаётся на сервере.
let challengeLoader;
async function browserCheck(sitekey){
  if(!challengeLoader)challengeLoader=new Promise((resolve,reject)=>{
    const script=document.createElement('script');
    script.src='https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit';
    script.onload=resolve;
    script.onerror=()=>{challengeLoader=null;reject(Error('Не удалось загрузить проверку браузера.'));};
    document.head.append(script);
  });
  await challengeLoader;
  return new Promise((resolve,reject)=>{
    const dialog=document.createElement('dialog');
    dialog.innerHTML='<h2>Проверка браузера</h2><p>Подтвердите, что вы человек.</p><div></div><button class="ghost">Отмена</button>';
    document.body.append(dialog);
    dialog.showModal();
    let widget;
    const finish=token=>{
      if(!dialog.isConnected)return;
      dialog.remove();
      if(widget!=null)window.turnstile.remove(widget);
      if(token)resolve(token);else reject(Error('Проверка браузера не пройдена. Повторите попытку.'));
    };
    dialog.oncancel=dialog.querySelector('button').onclick=()=>finish();
    try{
      widget=window.turnstile.render(dialog.querySelector('div'),{
        sitekey,action:'racion',size:'flexible',callback:finish,'error-callback':()=>finish(),'expired-callback':()=>finish()
      });
    }catch{finish();}
  });
}
