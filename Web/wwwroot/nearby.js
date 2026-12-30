'use strict';
// Геопозиция остаётся на устройстве. Сервер отдаёт один и тот же справочник всем.
function metres(a,b){
  const rad=Math.PI/180;
  const h=Math.sin((a.lat-b.lat)*rad/2)**2+
    Math.cos(a.lat*rad)*Math.cos(b.lat*rad)*Math.sin((a.lon-b.lon)*rad/2)**2;
  return Math.round(12742000*Math.asin(Math.sqrt(Math.min(1,h))));
}

const locate=$('#locate'), nearList=$('#nearby'), geoNote=$('#geoNote');
function clearNear(){
  nearList.replaceChildren();
  geoNote.textContent='Саратов и Энгельс · координаты остаются в браузере.';
}
$('#city').addEventListener('input',clearNear);
locate.onclick=async()=>{
  clearNear();
  if(!data || !['Саратов','Энгельс'].includes($('#city').value)){
    geoNote.textContent='Пока поиск рядом доступен в Саратове и Энгельсе. Выберите город или адрес вручную.';
    return;
  }
  if(!window.isSecureContext||!navigator.geolocation){
    geoNote.textContent='Геолокация требует HTTPS или localhost и поддержки браузера. Адрес можно выбрать вручную.';
    return;
  }
  const city=$('#city').value;
  locate.disabled=true;
  geoNote.textContent='Разрешите браузеру определить местоположение…';
  try{
    const {coords}=await new Promise((ok,fail)=>navigator.geolocation.getCurrentPosition(ok,fail,
      {timeout:12000,maximumAge:60000,enableHighAccuracy:true}));
    const response=await fetch('/saratov-osm.json');
    if(!response.ok)throw Error();
    const stores=await response.json();
    if(city!==$('#city').value)return;
    // Отдельно добавляем две проверенные точки витрины, которых может не быть на карте.
    if(city==='Саратов')stores.push(
      {chain:'magnit',lat:51.53937,lon:45.99322,address:'Емлютина, 44В'},
      {chain:'magnit',lat:51.540542,lon:46.025453,address:'Чапаева, 99/109'});
    const sorted=stores.map(s=>({...s,dist:metres({lat:coords.latitude,lon:coords.longitude},s)}))
      .filter(s=>s.dist<=15000).sort((a,b)=>a.dist-b.dist);
    geoNote.textContent=sorted.length?'По прямой в радиусе 15 км. Точность позиции ±'+Math.round(coords.accuracy)+
      ' м. Проверьте город и адрес на карте.':'В радиусе 15 км нет известных точек. Выберите адрес вручную.';
    if(!sorted.length)return;
    nearList.innerHTML='<select aria-label="Сеть рядом"><option value="">Все сети рядом</option>'+
      Object.entries(data.chains).map(([v,n])=>'<option value="'+v+'">'+esc(n)+'</option>').join('')+
      '</select><small><a target="_blank" rel="noopener noreferrer" href="https://www.openstreetmap.org/copyright">© Участники OpenStreetMap · ODbL</a> · 30.12.2026 · <button class="link" type="button">Скрыть</button></small><div></div>';
    nearList.querySelector('button').onclick=clearNear;
    const filter=nearList.querySelector('select'), list=nearList.querySelector('div');
    filter.onchange=()=>{
      const rows=sorted.filter(s=>!filter.value||s.chain===filter.value).slice(0,12);
      list.innerHTML=rows.map((s,i)=>{
        const url='https://www.openstreetmap.org/'+(s.ref||('?mlat='+s.lat+'&mlon='+s.lon+'#map=18/'+s.lat+'/'+s.lon));
        return '<div class="near"><span>'+esc(data.chains[s.chain])+' · '+(s.dist<1000?s.dist+' м':(s.dist/1000).toFixed(1)+' км')+
          '<small>'+esc(s.address||'Адрес не указан')+(s.building?' · по зданию':'')+'</small>'+
          '<a target="_blank" rel="noopener noreferrer" href="'+esc(url)+'">На карте ↗</a></span>'+
          (s.address?'<button type="button" class="ghost" data-near="'+i+'">Добавить</button>':'')+'</div>';
      }).join('')||'<small>В радиусе 15 км нет точек сети.</small>';
      list.querySelectorAll('button').forEach(button=>button.onclick=()=>{
        const {chain,address}=rows[+button.dataset.near];
        if(!points.some(p=>p.chain===chain&&p.address===address)){
          if(points.length>=10){geoNote.textContent='Уже выбрано 10 точек.';return;}
          points.push({chain,address,prices:{}});
        }
        if(!$('#byAddress').checked){$('#byAddress').checked=true;shops(null,points);}
        else displayPoints();
        button.textContent='Выбрано';
      });
    };
    filter.onchange();
  }catch(e){
    geoNote.textContent=(e.code===1?'Доступ к геолокации отклонён.':'Не удалось определить ближайшие магазины.')+' Выберите адрес вручную.';
  }finally{locate.disabled=false;}
};
