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
const daysText = n => n===1?'1 день':n===3?'3 дня':'7 дней';
const titles = ['Где покупать','План и бюджет','Приёмы пищи','Питание','Кухня'];
const equipment = {stove:'Плита',oven:'Духовка',air:'Аэрогриль',multi:'Мультиварка',micro:'Микроволновка',cold:'Без нагрева'};
const meals = ['Завтрак','Обед','Ужин','Полдник'];
const numbers = ['budget','mealCarbs','minKcal','maxKcal','minProtein','maxFat','maxCarbs'];
const flags = ['alternate','halal','vegetarian','diabetes','mixed','useCard','balanced','requireMeat'];
const quiz = $('#quiz'), out = $('#output'), modal = $('#modal'), content = $('#content');
let data, member, step=0;
async function api(url,body) {
  const r = await fetch('/api/'+url,body===undefined?{}:{method:'POST',
    headers:{'Content-Type':'application/json','X-Racion':'1'},body:JSON.stringify(body)});
  const value = await r.json().catch(()=>null);
  if (!r.ok) throw Error(r.status===429?'Слишком много запросов. Повторите через минуту.':
    typeof value==='string'?value:'Не удалось выполнить запрос. Проверьте данные.');
  return value;
}
function shops(selected=null) {
  const city = data.cities.find(c=>c.name===$('#city').value);
  if (!city.stores.includes(selected) && selected!=='*') selected=city.stores.length>1?'*':city.stores[0];
  $('#status').textContent=city.name==='Саратов'?'Магнит — цены конкретного магазина. Пятёрочка и Чижик — цены по Саратову с ShopoClick. Ассортимент ограничен.':'Цены магазина с magnit.ru.';
  $('#stores').innerHTML = (city.stores.length>1?[...city.stores,'*']:city.stores).map(name=>{
    const mark=name==='*'?'<b>'+icon('basket')+'</b>':
      name.startsWith('Пят')?'<b class="five">5</b>':name.startsWith('Чиж')?'<b class="bird">Ч</b>':'<b class="magnet">М</b>';
    return '<label class="shop">'+mark+esc(name==='*'?'Все магазины':name)+'<input type="radio" name="shop" value="'+esc(name)+'" '+(name===selected?'checked':'')+'></label>';
  }).join('');
}
const chosen = id => all('#'+id+' input:checked').map(i=>i.value);
function params(){
  const p={city:$('#city').value,store:chosen('stores')[0],people:+$('#people').value,days:+chosen('period')[0]};
  for(const k of numbers) p[k]=$('#'+k).value===''?null:+$('#'+k).value;
  for(const k of flags) p[k]=$('#'+k).checked;
  for(const k of ['pantry','methods','exclude']) p[k]=chosen(k);
  p.slots=chosen('slots').map(Number);
  if(!p.slots.some(n=>n===1||n===2)||p.vegetarian||p.halal)p.requireMeat=false;
  if(p.store!=='*')p.mixed=false;
  if(p.days===1)p.alternate=false;
  if(!p.diabetes)p.mealCarbs=null;
  return p;
}
function summary(){
  const p=params();
  $('#mix').hidden=p.store!=='*';
  $('#variety').hidden=$('#varietyHint').hidden=p.days===1;
  $('#varietyHint').textContent=p.alternate?'Два набора блюд будут сменять друг друга через день.':'Для максимальной экономии одно меню повторяется каждый день.';
  $('#halalNote').hidden=!p.halal;
  $('#carbRule').hidden=!p.diabetes;
  $('#meatLabel').hidden=!p.slots.some(n=>n===1||n===2);
  $('#mealCount').textContent='Выбрано на день · '+p.slots.length;
  const total=p.maxCarbs??200;
  const estimate=Math.floor(total/Math.max(3,p.slots.length));
  $('#sample').textContent='Подставить пример · '+estimate+' г';
  $('#sample').disabled=estimate<1;
  $('#sample').onclick=()=>{$('#mealCarbs').value=estimate;summary();};
  $('#estimate').textContent=(p.maxCarbs===null?'Учебный пример CDC, 200 г за день':'Ваш предел '+total+' г за день')+
    '. Делим поровну на '+Math.max(3,p.slots.length)+' приёма для примера. Это не персональная норма.';
  $('#halalNote').textContent='В этом режиме мясное блюдо необязательно. Учитываем только мясо с пометкой халяль. Состав и сертификаты проверьте самостоятельно.';
  $('#mealCarbs').disabled=!p.diabetes;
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
  if(data.cities.some(x=>x.name===p.city))$('#city').value=p.city;
  shops(p.store);
  all('#slots input').forEach(el=>el.checked=(p.slots??[0,1,2]).includes(+el.value));
  $('#people').value=p.people;
  for(const k of flags)$('#'+k).checked=p[k];
  for(const k of numbers)$('#'+k).value=p[k]??'';
  for(const id of ['pantry','exclude','methods']) all('#'+id+' input').forEach(i=>i.checked=p[id].includes(i.value));
  all('[name=days]').forEach(i=>i.checked=+i.value===p.days);
  modal.close();show(0);
}
async function init(){
  [data,member]=await Promise.all([api('config'),api('me')]);
  $('#account span').textContent=member.email?'Профиль':'Войти';
  $('#city').replaceChildren(...data.cities.map(c=>new Option(c.name,c.name)));
  if(data.cities.some(c=>c.name==='Саратов'))$('#city').value='Саратов';
  shops();
  for(const id of ['pantry','exclude','methods']){
    const items=id==='methods'?Object.entries(equipment).map(([key,name])=>({key,name})):data.foods;
    $('#'+id).innerHTML=items.map(x=>'<label><input type="checkbox" value="'+x.key+'" '+
      (['stove','cold'].includes(x.key)?'checked':'')+'>'+esc(x.name)+'</label>').join('');
  }
  show(0);
}
$('#city').onchange=()=>{shops();summary();};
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
    const result=await api('plan',p);
    if(member.email)member.last=p;
    render(result,p);
  }catch(err){$('#error').textContent=err.message;}
  finally{$('#loading').hidden=true;$('#next').disabled=$('#back').disabled=false;$('#next span').textContent='Подобрать рацион';}
};
function nutrition(n){
  return Math.round(n.kcal)+' ккал · Б '+Math.round(n.protein)+' · Ж '+Math.round(n.fat)+' · У '+Math.round(n.carbs)+' г';
}
function dish(d,people=1){
  return '<details><summary><span class="over">'+meals[d.slot]+' · '+d.minutes+' мин</span>'+esc(d.name)+
    '<small>'+nutrition(d.macros)+' на порцию</small></summary><p>'+d.methods.map(m=>equipment[m]).join(' / ')+
    '</p><ul>'+d.parts.map(x=>'<li>'+esc(x.food.name)+' — '+x.amount*people+' '+x.food.unit+'</li>').join('')+
    '</ul><strong>Как приготовить</strong><ol>'+d.instructions.map(x=>'<li>'+esc(x)+'</li>').join('')+'</ol>'+(d.source?'<a target="_blank" rel="noopener" href="https://www.russianfood.com/recipes/recipe.php?rid='+d.source+'">Основа рецепта · RussianFood</a>':'')+'</details>';
}
const when=s=>new Date(s).toLocaleString('ru-RU',{dateStyle:'short',timeStyle:'short'});
const dateText=s=>s.split('-').reverse().join('.');
const food=k=>data.foods.find(f=>f.key===k);
const photo=url=>url?'<img loading="lazy" referrerpolicy="no-referrer" class="thumb" alt="" src="'+esc(url)+'">':'';
document.addEventListener('error',e=>{if(e.target.matches?.('img.thumb'))e.target.hidden=true;},true);
const productLink=o=>'<a target="_blank" rel="noopener" href="'+esc(o.url)+'">'+esc(o.label)+' ↗</a>'+(o.card?' · По карте':'');
function unitPrice(o){
  const u=food(o.key).unit;
  return rub(o.price*(u==='шт'?1:1000)/o.size)+' / '+(u==='г'?'кг':u==='мл'?'л':'шт');
}
function amount({pack:o,count}){
  return o.weighed?count+' г × '+rub(o.price)+'/кг':
    count+' уп. × '+o.size+' '+food(o.key).unit+' по '+rub(o.price);
}
function compare(r,p){
  const stores=Object.keys(r.byStore);
  if(stores.length<2||!r.best.basket.length)return '';
  const best=Math.min(...Object.values(r.comparison));
  const cell=(n,min)=>n==null?'<td class="na">—</td>':'<td class="'+(n===min?'low':'')+'">'+rub(n)+'</td>';
  return '<div class="compare"><h2>Где выгоднее</h2><small>Стоимость нужного количества на '+daysText(p.days)+
    '. Для каждого продукта берём самые выгодные фасовки магазина. Выбранные вручную марки здесь не фиксируются. Прочерк означает, что цену не удалось подтвердить.</small>'+
    '<div class="scroll"><table><thead><tr><th>Продукты</th>'+stores.map(s=>'<th>'+esc(s)+'</th>').join('')+'</tr></thead><tbody>'+
    r.best.basket.map(line=>{
      const f=food(line.key), values=stores.map(s=>r.byStore[s][line.key]);
      const low=Math.min(...values.filter(v=>v!=null));
      return '<tr><th>'+esc(f.name)+' <small>'+line.required+' '+f.unit+'</small></th>'+values.map(v=>cell(v,low)).join('')+'</tr>';
    }).join('')+'</tbody><tfoot><tr><th>Вся корзина</th>'+stores.map(s=>r.comparison[s]==null?
      '<td class="na">Нет цен · '+Object.values(r.byStore[s]).filter(x=>x==null).length+'</td>':cell(r.comparison[s],best)).join('')+'</tr></tfoot></table></div></div>';
}
function render(r,p,saved=false){
  const {best,shortfall,sources}=r, cycle=best.cycle;
  const fixedMenu=cycle.map(d=>d.meals.map(m=>m.name));
  const products=Object.fromEntries(Object.entries(p.products??{}).filter(([k])=>r.options[k]));
  const exact={...p,fixedMenu,products};
  const delta=n=>(n>0?'+':'')+rub(n);
  const costInfo=n=>'Корзина '+rub(n)+' · '+delta(n-best.cost)+(p.budget!==null&&n>p.budget?' · сверх бюджета':'');
  const swapList=(day,i)=>r.changes.filter(x=>x.day===day&&x.position===i);
  const lines=best.basket.flatMap(l=>l.purchases.map(b=>({...b,need:l.required}))).sort((a,b)=>a.pack.store.localeCompare(b.pack.store));
  const stores=[...new Set(lines.map(b=>b.pack.store))];
  out.innerHTML='<div class="top"><button class="ghost" id="edit">← Изменить</button><button class="ghost" id="print">Печать / PDF</button>'+
    '<button class="primary" id="save">'+(saved?'Обновить цены':member.email?'Сохранить рацион':'Войти для сохранения')+'</button></div>'+
    '<div class="over">'+(saved?'Сохранённый рацион · ':'')+esc(p.city)+' · '+daysText(p.days)+' · '+p.people+' чел. · '+'Приёмов в день · '+cycle[0].meals.length+'</div>'+
    '<h1>Рацион за '+rub(best.cost)+'</h1><p>'+esc(stores.length===1?stores[0]:stores.length?best.store:'Из домашних запасов')+' · '+rub(best.cost/p.days/p.people)+' в день на человека</p>'+
    (shortfall?'<p class="error">Корзина дороже бюджета на '+rub(shortfall)+'. Лимит '+rub(p.budget)+'.</p>':
      p.budget!==null?'<p>Остаток бюджета '+rub(p.budget-best.cost)+'</p>':'')+
    '<small>'+(p.useCard?'С учётом карты Магнит':'Без цен по карте')+'. Цена весовых продуктов зависит от фактического веса. Проверьте наличие перед покупкой.</small>'+
    sources.map(s=>'<small class="'+(s.stale||s.unavailable?'error':'')+'">'+esc(s.name)+' · '+(s.unavailable?'витрина недоступна, пропущена':(s.date?'ShopoClick по городу за '+dateText(s.date):'magnit.ru')+' · '+(s.stale?'последняя успешная выгрузка ':'проверено ')+when(s.checkedAt))+'</small>').join('')+
    '<div class="results"><div><h2>Меню</h2><small>КБЖУ примерные на человека. Продукты на '+p.people+' чел. Откройте блюдо, чтобы увидеть шаги.</small>'+
    cycle.map((day,i)=>'<h3>'+(cycle.length===1?p.days===1?'На день':'Каждый день':i?'Чётные дни':'Нечётные дни')+'</h3><span class="over">'+nutrition(day.total)+'</span>'+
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
      modal.close();render(updated,request);scrollTo(0,y);
    }catch(err){popup('<h2>Не удалось пересчитать</h2><p>'+esc(err.message)+'</p><small>Предыдущий рацион сохранён на экране. Если товара больше нет, пересоберите меню через «Изменить».</small>');}
  }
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
  content.innerHTML='<h2>RussianFood</h2><p>Загружаем рецепты…</p>';
  try {
    const list=await api('ideas');
    content.innerHTML='<h2>RussianFood</h2><p>Идеи вне расчёта. Фильтры рациона к ним не применяются.</p>'+
      list.map(item=>'<details><summary>'+photo(item.image)+esc(item.title)+'</summary><div>Загрузка…</div></details>').join('');
    modal.scrollTop=0;
    all('#content details').forEach((el,i)=>el.ontoggle=async()=>{
      if(!el.open||el.dataset.loaded)return;
      const body=el.querySelector('div');
      try{
        const recipe=await api('ideas/'+list[i].id);
        body.innerHTML='<ul>'+recipe.ingredients.map(x=>'<li>'+esc(x)+'</li>').join('')+'</ul>'+
          '<ol>'+recipe.steps.map(x=>'<li>'+esc(x)+'</li>').join('')+'</ol>'+'<a href="'+esc(recipe.url)+'" target="_blank" rel="noopener">Оригинал на RussianFood</a>';
        el.dataset.loaded='1';
      }catch(e){body.textContent=e.message;}
    });
  }catch(e){content.textContent=e.message;}
}
function account(register=false){
  if(member.email){
    popup('<h2>Мой профиль</h2><p>'+esc(member.email)+'</p>'+
      (member.last?'<button id="last" class="primary">Вернуть настройки рациона</button>':'<p>После расчёта здесь появятся ваши настройки.</p>')+
      '<h3>Сохранённые рационы</h3>'+ (member.saved.map((m,i)=>'<button class="choice" data-open="'+i+'">'+esc(m.caption)+'<small>'+when(m.created)+'</small></button>').join('')||'<small>Нажмите «Сохранить рацион» после подбора.</small>')+
      '<button class="ghost" id="logout">Выйти</button>');
    all('[data-open]').forEach(b=>b.onclick=async()=>{
      try{
        const saved=await api('saved/'+member.saved[+b.dataset.open].id);
        restore(saved.preferences);
        render(saved.result,saved.preferences,true);
      }catch(err){popup(esc(err.message));}
    });
    if(member.last)$('#last').onclick=()=>restore(member.last);
    $('#logout').onclick=async()=>{await api('logout',{});location.reload();};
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
    const shelves=await api('prices?'+new URLSearchParams({city:p.city,store:p.store}));
    if(content.firstChild!==loading)return;
    const items=shelves.flatMap(s=>s.offers).filter(o=>!o.card||p.useCard);
    content.innerHTML='<h2>Товары и цены</h2>'+shelves.map(s=>s.unavailable?'<small>'+esc(s.unavailable)+' · нет ответа</small>':
      '<small>'+esc(s.offers[0].store)+' · '+s.offers.filter(o=>!o.card||p.useCard).length+' товаров · '+(s.stale?'последняя выгрузка ':'')+
      when(s.checkedAt)+(s.offers[0].sourceDate?' · по городу за '+dateText(s.offers[0].sourceDate):'')+'</small>').join('')+
      data.foods.map(f=>{
        const offers=items.filter(o=>o.key===f.key).sort((a,b)=>a.price/a.size-b.price/b.size);
        return offers.length?'<details><summary>'+esc(f.name)+' · '+offers.length+'<small>от '+unitPrice(offers[0])+'</small></summary>'+
          offers.map(o=>'<div class="buy">'+photo(o.image)+'<span>'+productLink(o)+'<small>'+esc(o.store)+' · '+unitPrice(o)+'</small></span><b>'+rub(o.price)+'<small>'+(o.weighed?'за кг':o.size+' '+f.unit)+'</small></b></div>').join('')+'</details>':'';
      }).join('');
  }catch(e){if(content.firstChild===loading)content.textContent=e.message;}
};
init().catch(e=>$('#error').textContent=e.message);
