'use strict';
const $ = s => document.querySelector(s), all = s => [...document.querySelectorAll(s)];
const paths = {
  user:'M16 8a4 4 0 1 1-8 0 4 4 0 1 1 8 0M4 21a8 7 0 0 1 16 0',
  pin:'M20 10c0 6-8 12-8 12S4 16 4 10a8 8 0 1 1 16 0M15 10a3 3 0 1 0-6 0 3 3 0 0 0 6 0',
  arrow:'M3 12h17m-7-7 7 7-7 7', down:'m6 9 6 6 6-6',
  info:'M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0M12 16v-5m0-4v.4',
  calendar:'M5 5h14q2 0 2 2v12q0 2-2 2H5q-2 0-2-2V7q0-2 2-2M7 3v4m10-4v4M3 10h18',
  bag:'M4 8h16l1 13H3L4 8m4 2V7a4 4 0 0 1 8 0v3',
  basket:'M2 9h20l-3 11H5L2 9m4 0 4-6m8 6-4-6M9 13v3m6-3v3'
};
const icon = k => '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="'+paths[k]+'"/></svg>';
all('[data-icon]').forEach(i => i.innerHTML=icon(i.dataset.icon));
const esc = s => String(s).replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;');
const rub = n => n.toLocaleString('ru-RU',{maximumFractionDigits:2})+' ₽';
const daysText = n => n+(n===1?' день':n<=4?' дня':' дней');
const titles = ['Где покупать','План и бюджет','Приёмы пищи','Питание','Кухня'];
const equipment = {stove:'Плита',oven:'Духовка',air:'Аэрогриль',multi:'Мультиварка',micro:'Микроволновка',cold:'Без нагрева'};
const meals = ['Завтрак','Обед','Ужин','Полдник'];
const numbers = ['budget','mealCarbs','minKcal','maxKcal','minProtein','maxFat','maxCarbs'];
const flags = ['vegetarian','diabetes','mixed','useCard','balanced','requireMeat','balancedPlate'];
const quiz = $('#quiz'), out = $('#output'), modal = $('#modal'), content = $('#content');
let data, member, step=0;
async function api(url,body,token=null) {
  const headers=token?{'X-Browser-Check':token}:{};
  const r=await fetch('/api/'+url,body===undefined?{headers}:{method:'POST',
    headers:{...headers,'Content-Type':'application/json','X-Racion':'1'},body:JSON.stringify(body)});
  const value = await r.json().catch(()=>null);
  if(r.status===428&&value?.siteKey&&!token)return api(url,body,await browserCheck(value.siteKey));
  if (!r.ok) throw Error(r.status===429?'Слишком много запросов. Повторите через минуту.':
    typeof value==='string'?value:'Не удалось выполнить запрос. Проверьте данные.');
  return value;
}
let points=[];
function displayPoints(){
  const active=$('#byAddress').checked;
  $('#cityStores').hidden=active;
  $('#addresses').hidden=$('#points').hidden=!active;
  $('#prices').disabled=active?!points.length:!chosen('stores').length;
  $('#points').innerHTML=points.map((point,i)=>'<div class="purchase"><strong>'+
    esc(data.chains[point.chain]+' · '+point.address)+'</strong><small>'+
    (Object.keys(point.prices).length?'Ваших цен · '+Object.keys(point.prices).length:
      point.chain==='magnit'?'Проверим адрес на magnit.ru':'Нужны цены с ценника или чека')+
    '</small><button type="button" class="link" data-edit-price="'+i+'">Ввести цены</button> '+
    '<button type="button" class="link" data-remove-point="'+i+'">Убрать</button></div>').join('');
  all('[data-remove-point]').forEach(b=>b.onclick=()=>{
    points.splice(+b.dataset.removePoint,1);
    displayPoints();
  });
  all('[data-edit-price]').forEach(b=>b.onclick=()=>editPrices(points[+b.dataset.editPrice]));
  all('#addresses input[data-chain]').forEach(el=>el.checked=points.some(p=>p.chain===el.dataset.chain&&p.address===el.value));
  summary();
}
function editPrices(point){
  popup('<h2>'+esc(data.chains[point.chain])+'</h2><p>'+esc(point.address)+'</p>'+
    '<p>Введите цену упаковки и её размер. Для товара на вес укажите цену за килограмм. Пустые строки пропускаются. При ручном вводе используются только ваши цены для этой точки.</p>'+
    '<form id="pointForm">'+data.foods.map(f=>{
      const current=point.prices[f.key];
      return '<fieldset data-key="'+f.key+'"><legend>'+esc(f.name)+'</legend><div class="pair">'+
        '<label>Цена, ₽<input type="number" min="0.01" max="1000000" step="0.01" value="'+(current?.price??'')+'"></label>'+
        '<label>В упаковке, '+esc(f.unit)+'<input type="number" min="1" max="50000" value="'+(current?.size??'')+'"></label></div>'+
        (f.unit==='г'?'<label class="tick"><input type="checkbox" '+(current?.weighed?'checked':'')+'>На вес, цена за кг</label>':'')+'</fieldset>';
    }).join('')+'<button class="primary">Применить цены</button></form>');
  const rows=all('#pointForm fieldset');
  for(const row of rows){
    const [price,size,weight]=row.querySelectorAll('input');
    row.oninput=()=>{size.disabled=!!weight?.checked;size.required=!!price.value&&!size.disabled;};
    row.oninput();
  }
  $('#pointForm').onsubmit=e=>{
    e.preventDefault();
    const prices={};
    for(const row of rows){
      const [price,size,weight]=row.querySelectorAll('input');
      if(price.value)prices[row.dataset.key]={price:+price.value,size:weight?.checked?1000:+size.value,weighed:!!weight?.checked};
    }
    point.prices=prices;
    modal.close();
    displayPoints();
  };
}
function addresses(city){
  for(const [chain,name] of Object.entries(data.chains)){
    const panel=document.createElement('details');
    panel.innerHTML='<summary>'+esc(name)+' · адреса</summary><small hidden></small><ul></ul><button type="button" class="link">Показать ещё</button>';
    $('#addresses').append(panel);
    const more=panel.querySelector('button');
    const note=panel.querySelector('small');
    let page=1;
    more.onclick=async()=>{
      more.disabled=true;
      more.textContent='Загружаем адреса…';
      try{
        const url='addresses?'+new URLSearchParams({city,chain,page});
        let result;
        try{
          result=await api(url);
          if(result.items.length){
            try{localStorage.setItem(url,JSON.stringify({result,time:Date.now()}));}catch{}
          }
        }catch(err){
          let saved;
          try{saved=JSON.parse(localStorage.getItem(url));}catch{}
          if(!saved?.result?.items?.length || Date.now()-saved.time>7*86400000)throw err;
          result=saved.result;
          note.hidden=false;
          note.textContent='Справочник недоступен. Сохранённые адреса от '+new Date(saved.time).toLocaleDateString('ru-RU')+'.';
        }
        if(!panel.isConnected)return;
        panel.querySelector('ul').insertAdjacentHTML('beforeend',result.items.map(x=>'<li><label class="tick"><input type="checkbox" data-chain="'+chain+'" value="'+esc(x)+'">'+esc(x)+'</label></li>').join(''));
        displayPoints();
        if(page===1&&!result.items.length)panel.querySelector('ul').textContent='В справочнике нет адресов этой сети.';
        page++;
        more.hidden=!result.more;
        more.textContent='Показать ещё';
      }catch(err){more.textContent=err.message+' Повторить';}
      finally{more.disabled=false;}
    };
    panel.ontoggle=()=>{if(panel.open&&page===1&&!more.disabled)more.click();};
    if(chain==='magnit')panel.open=true;
  }
  const extra=document.createElement('details');
  extra.innerHTML='<summary>Добавить адрес вручную</summary><label>Сеть<select>'+
    Object.entries(data.chains).map(([key,name])=>'<option value="'+key+'">'+esc(name)+'</option>').join('')+
    '</select></label><label>Улица и дом<input type="text" maxlength="160" placeholder="Например, Огородная, 225В"></label>'+
    '<button type="button" class="link">Добавить магазин</button>';
  $('#addresses').append(extra);
  extra.querySelector('button').onclick=()=>{
    const field=extra.querySelector('input');
    const chain=extra.querySelector('select').value;
    const address=field.value.trim();
    if(!address||points.some(p=>p.chain===chain&&p.address===address))return;
    if(points.length>=10){$('#error').textContent='Можно выбрать до 10 точек.';return;}
    points.push({chain,address,prices:{}});
    field.value='';
    displayPoints();
  };
}
let shopRequest=0;
async function shops(selected=null,savedPoints=[]) {
  const request=++shopRequest;
  const query=$('#city').value.trim().toLowerCase();
  const city=data.cities.find(c=>c.name.toLowerCase()===query);
  $('#stores').replaceChildren();
  $('#addresses').replaceChildren();
  points=structuredClone(savedPoints);
  displayPoints();
  $('#prices').disabled=!points.length;
  $('#status').textContent=city?'Проверяем магазины…':'Выберите город из списка.';
  if(!city)return;
  $('#city').value=city.name;
  if($('#byAddress').checked){
    $('#status').textContent='Выберите до 10 точек. Адреса Магнита проверяем по два одновременно. Для Пятёрочки и Чижика введите цены по каждому адресу. Городские цены исключены.';
    addresses(city.name);
    return;
  }
  let stores;
  try{stores=await api('stores?'+new URLSearchParams({city:city.name}));}
  catch(err){if(request===shopRequest)$('#status').textContent=err.message;return;}
  if(request!==shopRequest)return;
  $('#prices').disabled=!stores.length;
  $('#status').textContent=stores.length?'Каталоги без адреса показывают цены по городу.':'Городской каталог недоступен. Выберите сравнение по адресам.';
  if(!stores.includes(selected))selected=stores.length>1?'*':stores[0];
  $('#stores').innerHTML = (stores.length>1?[...stores,'*']:stores).map(name=>{
    const mark=name==='*'?'<b>'+icon('basket')+'</b>':
      name.startsWith('Пят')?'<b class="five">5</b>':name.startsWith('Чиж')?'<b class="bird">Ч</b>':'<b class="magnet">М</b>';
    return '<label class="shop">'+mark+esc(name==='*'?'Все магазины':name)+'<input type="radio" name="shop" value="'+esc(name)+'" '+(name===selected?'checked':'')+'></label>';
  }).join('');
  summary();
}
const chosen = id => all('#'+id+' input:checked').map(i=>i.value);
function recentMenus(){
  try{return JSON.parse(sessionStorage.getItem('recentMenus')??'[]');}catch{return [];}
}
function params(){
  const p={city:$('#city').value,store:chosen('stores')[0],people:+$('#people').value,days:+chosen('period')[0]};
  if($('#byAddress').checked&&points.length){
    p.points=structuredClone(points);
    p.store='*';
  }
  for(const k of numbers) p[k]=$('#'+k).value===''?null:+$('#'+k).value;
  for(const k of flags) p[k]=$('#'+k).checked;
  for(const k of ['pantry','methods','exclude']) p[k]=chosen(k);
  p.slots=chosen('slots').map(Number);
  if(!p.slots.some(n=>n===1||n===2))p.balancedPlate=p.requireMeat=false;
  if(p.vegetarian)p.requireMeat=false;
  if(p.store!=='*')p.mixed=false;
  p.daily=p.days>1&&$('#schedule').value==='daily';
  p.alternate=p.days>1&&$('#schedule').value==='alternate';
  return p;
}
function summary(){
  const p=params();
  $('#mix').hidden=p.store!=='*'||p.points?.length===1;
  $('#variety').hidden=p.days===1;
  $('#fresh').disabled=!p.balanced;
  $('#target').textContent=!p.balanced?'Подберём экономичный вариант.':
    p.budget>0?'Ориентир на весь срок — '+rub(p.budget*0.9)+'. Оставим по возможности 10% в запасе.':
    'Предпочтём разные продукты, овощи и источники белка.';
  $('#plateRule').hidden=!p.slots.some(n=>n===1||n===2);
  $('#meatLabel').hidden=$('#plateRule').hidden||p.vegetarian;
  $('#mealCount').textContent='Выбрано на день · '+p.slots.length;
  const total=p.maxCarbs??200;
  const estimate=p.slots.length?Math.floor(total/p.slots.length):0;
  $('#sample').textContent='Подставить пример · '+estimate+' г';
  $('#sample').disabled=estimate<1;
  $('#sample').onclick=()=>{$('#mealCarbs').value=estimate;summary();};
  $('#estimate').textContent=(p.maxCarbs===null?'Учебный пример CDC, 200 г за день':'Ваш предел '+total+' г за день')+
    '. Для примера делим поровну на выбранные приёмы ('+p.slots.length+').';
  $('#duration').textContent=daysText(p.days);
  $('#portion').textContent=p.people+' '+(p.people===1?'человек':p.people<5?'человека':'человек');
  $('#limit').textContent=p.budget===null?(p.balanced?'Без лимита':'Минимальная цена'):'До '+rub(p.budget);
}
function show(n){
  step=n;
  quiz.hidden=false; out.hidden=true;
  $('#step').textContent='Шаг '+(n+1)+' из 5';
  $('#phase').textContent=titles[n];
  all('section').forEach((el,i)=>el.hidden=i!==n);
  all('.track b').forEach((el,i)=>el.classList.toggle('filled',i<=n));
  $('#back').hidden=!n;
  $('#next span').textContent=n===4?'Подобрать рацион':'Далее';
  $('#error').textContent='';
  summary(); scrollTo(0,0);
}
function restore(p){
  $('#city').value=p.city;
  $('#byAddress').checked=!!p.points;
  shops(p.store,p.points??[]);
  all('#slots input').forEach(el=>el.checked=(p.slots??[0,1,2]).includes(+el.value));
  $('#people').value=p.people;
  $('#schedule').value=p.daily?'daily':p.alternate?'alternate':'repeat';
  for(const k of flags)$('#'+k).checked=p[k];
  for(const k of numbers)$('#'+k).value=p[k]??'';
  for(const id of ['pantry','exclude','methods']) all('#'+id+' input').forEach(i=>i.checked=p[id].includes(i.value));
  all('[name=days]').forEach(i=>i.checked=+i.value===p.days);
  modal.close();show(0);
}
async function init(){
  [data,member]=await Promise.all([api('config'),api('me')]);
  $('#account span').textContent=member.email?'Профиль':'Войти';
  $('#cities').replaceChildren(...data.cities.map(c=>new Option(c.name,c.name)));
  if(data.cities.some(c=>c.name==='Саратов'))$('#city').value='Саратов';
  shops();
  for(const id of ['pantry','exclude','methods']){
    const items=id==='methods'?Object.entries(equipment).map(([key,name])=>({key,name})):data.foods;
    $('#'+id).innerHTML=items.map(x=>'<label><input type="checkbox" value="'+x.key+'" '+
      (['stove','cold'].includes(x.key)?'checked':'')+'>'+esc(x.name)+'</label>').join('');
  }
  show(0);
}
$('#city').oninput=()=>{if(data)shops();};
$('#byAddress').onchange=()=>shops(null,points);
$('#addresses').onchange=e=>{
  const el=e.target;
  const chain=el.dataset.chain;
  if(!chain)return;
  if(el.checked){
    if(points.length>=10){el.checked=false;$('#error').textContent='Можно выбрать до 10 точек.';return;}
    points.push({chain,address:el.value,prices:{}});
  }else points=points.filter(p=>p.chain!==chain||p.address!==el.value);
  displayPoints();
};
$('#questions').oninput=summary;
$('#questions').onchange=summary;
$('#questions').addEventListener('invalid',e=>{
  const el=e.target.closest('details');if(el)el.open=true;
},true);
$('#planner').onclick=()=>show(0);
$('#back').onclick=()=>show(step-1);
$('#questions').onsubmit=async e=>{
  e.preventDefault();
  const p=params();
  $('#error').textContent='';
  if(!p.store){$('#error').textContent='Выберите город и хотя бы один магазин.';return;}
  if(step===2&&!p.slots.length){$('#error').textContent='Отметьте хотя бы один приём пищи.';return;}
  if(step===3 && p.minKcal!==null && p.maxKcal!==null && p.minKcal>p.maxKcal){
    $('#error').textContent='Минимум калорий превышает максимум.';return;
  }
  if(step<4)return show(step+1);
  if(!p.methods.length){$('#error').textContent='Выберите способ приготовления.';return;}
  $('#next').disabled=true;
  $('#next span').textContent='Загружаем цены…';
  $('#back').disabled=true;
  $('#loading').hidden=false;
  try{
    if(p.balanced&&$('#fresh').checked)p.recent=recentMenus().flat();
    const result=await api('plan',p);
    if(member.email)member.last=p;
    render(result,p);
  }catch(err){$('#error').textContent=err.message;}
  finally{$('#loading').hidden=true;$('#next').disabled=$('#back').disabled=false;$('#next span').textContent='Подобрать рацион';}
};
function nutrition(n){
  return Math.round(n.kcal)+' ккал · Б '+Math.round(n.protein)+' · Ж '+Math.round(n.fat)+' · У '+Math.round(n.carbs)+' г';
}
function instructions(steps,images=[]){
  return '<ol class="recipeSteps">'+steps.map((step,i)=>'<li>'+
    (images[i]?photo(images[i]):'')+'<div><strong>Шаг '+(i+1)+'</strong><p>'+esc(step)+'</p></div></li>').join('')+'</ol>';
}
function dish(d,people=1){
  const meat=d.parts.filter(x=>x.food.meat).map(x=>esc(x.food.name)+' · '+x.amount+' г на человека').join(', ');
  return '<details><summary><span class="over">'+meals[d.slot]+' · '+d.minutes+' мин</span>'+esc(d.name)+
    (meat?'<small class="over">'+meat+'</small>':'')+
    '<small>'+nutrition(d.macros)+' на порцию</small><span class="link">Пошаговый рецепт · '+d.instructions.length+' '+(d.instructions.length===1?'шаг':d.instructions.length<5?'шага':'шагов')+'</span></summary><p>'+d.methods.map(m=>equipment[m]).join(' / ')+
    '</p><ul>'+d.parts.map(x=>'<li>'+esc(x.food.name)+' — '+x.amount*people+' '+x.food.unit+'</li>').join('')+
    '</ul><strong>Как приготовить</strong>'+instructions(d.instructions)+
    (d.source?'<button type="button" class="link" data-recipe="'+d.source+'">Пошаговый фоторецепт · RussianFood</button>':'')+'</details>';
}
document.addEventListener('click',async e=>{
  const button=e.target.closest('[data-recipe]');
  if(!button)return;
  button.disabled=true;
  try{
    const recipe=await api('ideas/'+button.dataset.recipe);
    button.insertAdjacentHTML('afterend','<h3>'+esc(recipe.title)+'</h3><small>Оригинальный рецепт. Порции и состав могут отличаться.</small>'+
      instructions(recipe.steps,recipe.images)+'<a href="'+esc(recipe.url)+'" target="_blank" rel="noopener">Оригинал на RussianFood</a>');
    button.remove();
  }catch{
    button.textContent='Фото недоступны · Повторить';
    button.disabled=false;
  }
});
const when=s=>new Date(s).toLocaleString('ru-RU',{dateStyle:'short',timeStyle:'short'});
const dateText=s=>s.split('-').reverse().join('.');
const food=k=>data.foods.find(f=>f.key===k);
const photo=url=>url?'<img loading="lazy" referrerpolicy="no-referrer" class="thumb" alt="" src="'+esc(url)+'">':'';
document.addEventListener('error',e=>{if(e.target.matches?.('img.thumb'))e.target.hidden=true;},true);
const productLink=o=>o.url?'<a target="_blank" rel="noopener" href="'+esc(o.url)+'">'+esc(o.label)+' ↗</a>'+(o.card?' · По карте':''):esc(o.label);
function rate(o){
  const u=food(o.key).unit;
  return o.weighed?o.price:o.price*(u==='г'||u==='мл'?1000:1)/o.size;
}
function unitPrice(o){
  const u=food(o.key).unit;
  return rub(rate(o))+' / '+(u==='г'?'кг':u==='мл'?'л':u);
}
function amount({pack:o,count}){
  return o.weighed?count+' г × '+rub(o.price)+'/кг':
    count+' уп. × '+o.size+' '+food(o.key).unit+' по '+rub(o.price);
}
function compare(r,p){
  const stores=r.sources.map(s=>s.name);
  if(stores.length<2||!r.best.basket.length)return '';
  const best=Math.min(...Object.values(r.comparison));
  const cell=(n,min)=>n==null?'<td class="na">—</td>':'<td class="'+(n===min?'low':'')+'">'+rub(n)+'</td>';
  return '<div class="compare"><h2>Где выгоднее</h2><small>Стоимость нужного количества на '+daysText(p.days)+
    '. Для каждого продукта берём самые выгодные фасовки магазина. Выбранные вручную марки здесь не фиксируются. Прочерк означает, что цену не удалось подтвердить.</small>'+
    (p.commonBasket?'<small>Меню подобрано из товаров, на которые у ответивших магазинов есть цены.</small>':
      Object.keys(r.byStore).length>1&&Object.keys(r.comparison).length<Object.keys(r.byStore).length?
        '<button class="ghost" id="commonBasket">Подобрать общую корзину</button>':'')+
    '<div class="scroll"><table><thead><tr><th>Продукты</th>'+stores.map(s=>'<th>'+esc(s)+'</th>').join('')+'</tr></thead><tbody>'+
    r.best.basket.map(line=>{
      const f=food(line.key), values=stores.map(s=>r.byStore[s]?.[line.key]);
      const low=Math.min(...values.filter(v=>v!=null));
      return '<tr><th>'+esc(f.name)+' <small>'+line.required+' '+f.unit+'</small></th>'+values.map(v=>cell(v,low)).join('')+'</tr>';
    }).join('')+'</tbody><tfoot><tr><th>Вся корзина</th>'+stores.map(s=>r.comparison[s]==null?
      '<td class="na">'+(r.byStore[s]?'Нет цен · '+Object.values(r.byStore[s]).filter(x=>x==null).length:'Нет подтверждённых цен')+'</td>':cell(r.comparison[s],best)).join('')+'</tr></tfoot></table></div></div>';
}
function render(r,p,saved=false){
  const {best,shortfall,sources}=r, cycle=best.cycle;
  const fixedMenu=cycle.map(d=>d.meals.map(m=>m.name));
  if(!saved&&!p.fixedMenu){
    try{sessionStorage.setItem('recentMenus',JSON.stringify([fixedMenu.flat(),...recentMenus()].slice(0,2)));}catch{}
  }
  const products=Object.fromEntries(Object.entries(p.products??{}).filter(([k])=>r.options[k]));
  const exact={...p,fixedMenu,products};
  const delta=n=>(n>0?'+':'')+rub(n);
  const costInfo=n=>'Корзина '+rub(n)+' · '+delta(n-best.cost)+(p.budget!==null&&n>p.budget?' · сверх бюджета':'');
  const swapList=(day,i)=>r.changes.filter(x=>x.day===day&&x.position===i);
  const lines=best.basket.flatMap(l=>l.purchases.map(b=>({...b,need:l.required}))).sort((a,b)=>a.pack.store.localeCompare(b.pack.store));
  const stores=[...new Set(lines.map(b=>b.pack.store))];
  out.innerHTML='<div class="top"><button class="ghost" id="edit">← Изменить</button><button class="ghost" id="different">Другое меню</button><button class="ghost" id="print">Печать / PDF</button>'+
    '<button class="primary" id="save">'+(saved?'Обновить цены':member.email?'Сохранить рацион':'Войти для сохранения')+'</button></div>'+
    '<div class="over">'+(saved?'Сохранённый рацион · ':'')+esc(p.city)+' · '+daysText(p.days)+' · '+p.people+' чел. · '+'Приёмов в день · '+cycle[0].meals.length+'</div>'+
    '<h1>Рацион за '+rub(best.cost)+'</h1><p>'+esc(stores.length===1?stores[0]:stores.length?best.store:'Из домашних запасов')+' · '+rub(best.cost/p.days/p.people)+' в день на человека</p>'+
    (shortfall?'<p class="error">Корзина дороже бюджета на '+rub(shortfall)+'. Лимит '+rub(p.budget)+'.</p>':
      p.budget!==null?'<p>Остаток бюджета '+rub(p.budget-best.cost)+'</p>':'')+
    '<small>'+(p.useCard?'С учётом карты Магнит':'Без цен по карте')+'. Цена весовых продуктов зависит от фактического веса. Проверьте наличие перед покупкой.</small>'+
    sources.map((s,i)=>'<small class="'+(s.stale||s.unavailable?'error':'')+'">'+esc(s.name)+' · '+(s.unavailable?'нет подтверждённых цен':Object.keys(p.points?.[i]?.prices??{}).length?'ваши цены':(s.date?'ShopoClick по городу за '+dateText(s.date):'magnit.ru')+' · '+(s.stale?'последняя успешная выгрузка ':'проверено ')+when(s.checkedAt))+'</small>').join('')+
    '<div class="results"><div><h2>Меню</h2><small>КБЖУ примерные на человека. Продукты на '+p.people+' чел. Откройте блюдо, чтобы увидеть шаги.</small>'+
    cycle.map((day,i)=>'<h3>'+(p.daily?'День '+(i+1):cycle.length===1?p.days===1?'На день':'Каждый день':i?'Чётные дни':'Нечётные дни')+'</h3><span class="over">'+nutrition(day.total)+'</span>'+
      day.meals.map((d,j)=>'<div class="meal">'+dish(d,p.people)+(swapList(i,j).length?'<button class="link" data-swap="'+i+','+j+'">Заменить блюдо · '+swapList(i,j).length+'</button>':'<small>Нет замены с этими условиями</small>')+'</div>').join('')).join('')+
    '</div><div><h2>Список покупок</h2><small>На весь срок, без масла, соли, перца и ваших запасов.</small>'+
    (lines.map((b,i)=>{
      const o=b.pack,k=o.key,line=best.basket.find(l=>l.key===k);
      return (i===0||lines[i-1].pack.store!==o.store?'<h3>'+esc(o.store)+' · '+rub(lines.filter(x=>x.pack.store===o.store).reduce((a,x)=>a+x.cost,0))+'</h3>':'')+
      '<div class="purchase"><label class="buy"><input type="checkbox" aria-label="Куплено">'+photo(o.image)+'<span>'+productLink(o)+
      '<small>'+amount(b)+' · нужно '+b.need+' '+food(k).unit+'</small></span><b>'+rub(b.cost)+'</b></label>'+
      (r.options[k].length>1||products[k]||line.purchases.length>1?'<button class="link" data-product="'+k+'">'+(products[k]?'Изменить выбор':'Выбрать товар')+' · '+r.options[k].length+'</button>':'')+'</div>';
    }).join('')||'<p>Все продукты уже есть дома.</p>')+
    '</div></div>'+compare(r,p);
  quiz.hidden=true;out.hidden=false;
  $('#different').onclick=()=>recalc({...p,balanced:true,fixedMenu:null,products,recent:[...new Set([...fixedMenu.flat(),...recentMenus().flat()])].slice(0,56)});
  $('#edit').onclick=()=>restore(p);
  $('#print').onclick=()=>{
    const folded=all('#output details:not([open])');
    folded.forEach(d=>d.open=true);
    window.print();
    folded.forEach(d=>d.open=false);
  };
  async function recalc(request){
    const y=scrollY;
    popup('<h2>Пересчитываем…</h2><p>Проверяем товары и стоимость корзины.</p>');
    try{
      const updated=await api('plan',request);
      if(member.email)member.last=request;
      modal.close();
      render(updated,request);
      scrollTo(0,y);
      if(!request.fixedMenu&&request.recent&&JSON.stringify(fixedMenu)===JSON.stringify(updated.best.cycle.map(day=>day.meals.map(m=>m.name))))
        popup('<h2>Меню осталось прежним</h2><p>Попробуйте изменить ограничения, запас продуктов или бюджет.</p>');
    }catch(err){popup('<h2>Не удалось пересчитать</h2><p>'+esc(err.message)+'</p><small>Предыдущий рацион сохранён на экране. Если товара больше нет, пересоберите меню через «Изменить».</small>');}
  }
  if($('#commonBasket'))$('#commonBasket').onclick=()=>recalc({...p,commonBasket:true,fixedMenu:null,products:null});
  $('#save').onclick=async()=>{
    if(saved)return recalc(exact);
    if(!member.email)return account();
    if(!r.id||guest)return recalc(exact);
    try{
      await api('saved/'+r.id,{});
      member=await api('me');
      $('#save').textContent='Сохранено в профиле ✓';
      $('#save').disabled=true;
    }catch(err){
      popup('<p>'+esc(err.message)+'</p><button class="primary" id="reload">Обновить расчёт</button>');
      $('#reload').onclick=()=>recalc(exact);
    }
  };
  const guest=!member.email;
  all('[data-swap]').forEach(button=>button.onclick=()=>{
    const [day,pos]=button.dataset.swap.split(',').map(Number);
    const options=swapList(day,pos);
    popup('<h2>Заменить блюдо</h2><p>'+esc(fixedMenu[day][pos])+' · '+rub(best.cost)+' за всё меню</p>'+
      options.map(x=>dish(x.dish,p.people)+'<button class="choice" data-choose>Выбрать · '+costInfo(x.cost)+'</button>').join(''));
    all('[data-choose]').forEach((b,index)=>b.onclick=()=>{
      const next=fixedMenu.map(row=>[...row]);
      next[day][pos]=options[index].dish.name;
      recalc({...exact,fixedMenu:next});
    });
  });
  all('[data-product]').forEach(button=>button.onclick=()=>{
    const k=button.dataset.product, options=r.options[k], line=best.basket.find(l=>l.key===k);
    popup('<h2>'+esc(food(k).name)+'</h2><p>Нужно '+line.required+' '+food(k).unit+' · сейчас '+rub(line.cost)+'</p>'+
      '<button class="ghost" id="automatic">Снова выбирать по цене</button>'+
      options.map(l=>{
        const b=l.purchases[0],o=b.pack;
        return '<button class="choice" data-choose>'+photo(o.image)+esc(o.label)+'<small>'+esc(o.store)+' · '+amount(b)+(o.card?' · По карте':'')+'</small>'+
          '<strong>'+rub(l.cost)+' · '+unitPrice(o)+'</strong><small>'+costInfo(best.cost-line.cost+l.cost)+'</small></button>';
      }).join(''));
    $('#automatic').onclick=()=>{const next={...products};delete next[k];recalc({...exact,products:next});};
    all('[data-choose]').forEach((b,index)=>b.onclick=()=>recalc({...exact,products:{...products,[k]:options[index].purchases[0].pack.id}}));
  });
  scrollTo(0,0);
}

function popup(html){
  content.innerHTML=html;
  if(!modal.open)modal.showModal();
  modal.scrollTop=0;
}
$('#closeBottom').onclick=$('.close').onclick=()=>modal.close();
$('#recipes').onclick=()=>{
  popup('<h2>Рецепты</h2><p>Блюда для подбора · '+data.dishes.length+'</p><button id="ideas" class="ghost">Ещё рецепты с RussianFood</button>'+
    data.dishes.map(d=>dish(d)).join(''));
  $('#ideas').onclick=ideas;
};
async function ideas(){
  popup('<h2>RussianFood</h2><p>Пошаговые рецепты с сайта. В расчёт меню входят только проверенные порции и продукты.</p>'+
    '<form id="ideaPage"><label>Страница<input type="number" min="1" max="1000" value="1" required></label>'+
    '<button class="ghost">Открыть</button></form><div id="ideaRows"></div><small id="ideaStatus" role="status"></small><button class="primary" id="moreIdeas">Показать ещё</button>');
  const rows=$('#ideaRows'),status=$('#ideaStatus'),more=$('#moreIdeas'),form=$('#ideaPage'),field=form.querySelector('input');
  let page=1,seen=new Set();
  try{page=Number(sessionStorage.getItem('recipePage'))||1;}catch{}
  async function loadPage(n,reset){
    if(more.disabled||n<1||n>1000)return;
    more.disabled=field.disabled=form.querySelector('button').disabled=true;
    status.textContent='Загружаем страницу '+n+'…';
    try{
      const list=await api('ideas?page='+n);
      if(!rows.isConnected)return;
      if(reset){seen.clear();rows.replaceChildren();}
      let count=0;
      for(const item of list){
        if(seen.has(item.id))continue;
        seen.add(item.id);count++;
        const el=document.createElement('details');
        el.innerHTML='<summary>'+photo(item.image)+esc(item.title)+'</summary><div>Загрузка…</div>';
        rows.append(el);
        el.ontoggle=async()=>{
          if(!el.open||el.dataset.loaded)return;
          el.dataset.loaded='1';
          const body=el.querySelector('div');
          try{
            const recipe=await api('ideas/'+item.id+'?page='+n);
            body.innerHTML='<ul>'+recipe.ingredients.map(x=>'<li>'+esc(x)+'</li>').join('')+'</ul>'+
              instructions(recipe.steps,recipe.images)+'<a href="'+esc(recipe.url)+'" target="_blank" rel="noopener">Оригинал на RussianFood</a>';
          }catch(e){body.textContent=e.message;delete el.dataset.loaded;}
        };
      }
      field.value=n;
      page=n+1;
      more.hidden=!count||page>1000;
      status.textContent=count?'Загружено · '+seen.size+' рецептов':'На этой странице нет новых рецептов.';
      try{sessionStorage.setItem('recipePage',more.hidden?'1':String(page));}catch{}
    }catch(e){status.textContent=e.message;more.hidden=false;page=n;}
    finally{more.disabled=field.disabled=form.querySelector('button').disabled=false;}
  }
  more.onclick=()=>loadPage(page,false);
  form.onsubmit=e=>{e.preventDefault();loadPage(+field.value,true);};
  await loadPage(page,true);
}
function account(register=false){
  if(member.email){
    popup('<h2>Мой профиль</h2><p>'+esc(member.email)+'</p>'+
      (member.last?'<button id="last" class="primary">Вернуть настройки рациона</button>':'<p>После расчёта здесь появятся ваши настройки.</p>')+
      '<h3>Сохранённые рационы</h3>'+ (member.saved.map((m,i)=>'<button class="choice" data-open="'+i+'">'+esc(m.caption)+'<small>'+when(m.created)+'</small></button><button class="link" data-remove="'+i+'">Удалить</button>').join('')||'<small>Нажмите «Сохранить рацион» после подбора.</small>')+
      '<button class="ghost" id="logout">Выйти</button>');
    all('[data-remove]').forEach(b=>b.onclick=async()=>{
      const plan=member.saved[+b.dataset.remove];
      if(!confirm('Удалить сохранённый рацион «'+plan.caption+'»?'))return;
      try{await api('saved/'+plan.id+'/remove',{});member=await api('me');account();}
      catch(e){popup(esc(e.message));}
    });
    all('[data-open]').forEach(b=>b.onclick=async()=>{
      try{
        const saved=await api('saved/'+member.saved[+b.dataset.open].id);
        restore(saved.preferences);
        render(saved.result,saved.preferences,true);
      }catch(err){popup(esc(err.message));}
    });
    if(member.last)$('#last').onclick=()=>restore(member.last);
    $('#logout').onclick=async()=>{await api('logout',{});try{sessionStorage.removeItem('recentMenus');}catch{}location.reload();};
    return;
  }
  popup('<h2>'+(register?'Регистрация':'Вход')+'</h2><p>В аккаунте сохраняются настройки последнего расчёта, включая ограничения питания.</p>'+
    '<form id="auth"><label>Электронная почта<input type="email" autocomplete="email" id="email" required></label>'+
    '<label>Пароль<input type="password" placeholder="От 8 символов" id="password" autocomplete="'+(register?'new':'current')+'-password" required minlength="8" maxlength="128"></label>'+
    '<div class="error" role="alert"></div><button class="primary">'+(register?'Создать аккаунт':'Войти')+'</button></form>'+
    '<button id="switch" class="ghost">'+(register?'Уже есть аккаунт':'Зарегистрироваться')+'</button>');
  $('#switch').onclick=()=>account(!register);
  $('#auth').onsubmit=async e=>{
    e.preventDefault();
    try{
      await api('auth/'+(register?'register':'login'),{email:$('#email').value,password:$('#password').value});
      member=await api('me');
      $('#account span').textContent='Профиль';
      if(!out.hidden&&$('#save'))$('#save').textContent='Обновить для сохранения';
      account();
    }catch(err){$('#auth .error').textContent=err.message;}
  };
}
$('#account').onclick=()=>account();
$('#prices').onclick=async()=>{
  const p=params();
  popup('<h2>Товары и цены</h2><p>Проверяем витрины. Первая загрузка может занять несколько минут. Можно закрыть окно и продолжить анкету.</p>');
  const loading=content.firstChild;
  try {
    const shelves=p.points?await api('point-prices',p):await api('prices?'+new URLSearchParams({city:p.city,store:p.store}));
    if(content.firstChild!==loading)return;
    const items=shelves.flatMap(s=>s.offers).filter(o=>!o.card||p.useCard);
    const rows=data.foods.filter(f=>items.some(o=>o.key===f.key));
    const prices=p.points&&shelves.length>1?'<div class="scroll"><table><thead><tr><th>Товар</th>'+
      shelves.map(s=>'<th>'+esc(s.unavailable??s.offers[0].store)+'</th>').join('')+'</tr></thead><tbody>'+
      rows.map(f=>{
        const best=shelves.map(s=>s.offers.filter(o=>o.key===f.key&&(!o.card||p.useCard)).sort((a,b)=>rate(a)-rate(b))[0]);
        const low=Math.min(...best.filter(Boolean).map(rate));
        return '<tr><th>'+esc(f.name)+'</th>'+best.map(o=>o?'<td class="'+(rate(o)===low?'low':'')+'">'+unitPrice(o)+'</td>':'<td>—</td>').join('')+'</tr>';
      }).join('')+'</tbody></table></div>':'';
    content.innerHTML='<h2>Товары и цены</h2>'+shelves.map(s=>s.unavailable?'<small>'+esc(s.unavailable)+' · нет ответа</small>':
      '<small>'+esc(s.offers[0].store)+' · '+s.offers.filter(o=>!o.card||p.useCard).length+' товаров · '+(s.stale?'последняя выгрузка ':'')+
      when(s.checkedAt)+(s.offers[0].sourceDate?' · по городу за '+dateText(s.offers[0].sourceDate):'')+'</small>').join('')+
      prices+rows.map(f=>{
        const offers=items.filter(o=>o.key===f.key).sort((a,b)=>rate(a)-rate(b));
        return offers.length?'<details><summary>'+esc(f.name)+' · '+offers.length+'<small>от '+unitPrice(offers[0])+'</small></summary>'+
          offers.map(o=>'<div class="buy">'+photo(o.image)+'<span>'+productLink(o)+'<small>'+esc(o.store)+' · '+unitPrice(o)+'</small></span><b>'+rub(o.price)+'<small>'+(o.weighed?'за кг':o.size+' '+f.unit)+'</small></b></div>').join('')+'</details>':'';
      }).join('');
  }catch(e){if(content.firstChild===loading)content.textContent=e.message;}
};
init().catch(e=>$('#error').textContent=e.message);
