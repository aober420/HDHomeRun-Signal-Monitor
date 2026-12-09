(function () {
 'use strict';
 var styleId='signalMonitorFirmwareMenuStyle';
 if(document.getElementById(styleId))return;

 var menuId='app-user-menu',avatarSelector='button[aria-controls="app-user-menu"]';
 var itemClass='signalMonitorFirmwareItem',hostClass='signalMonitorFirmwareHost';
 var avatarDot='signalMonitorFirmwareAvatarDot',menuDot='signalMonitorFirmwareMenuDot';
 var url='#/configurationpage?name=signalmonitor&tab=firmware';
 var userId=null,authorized=false,count=0,nextCheck=0,pending=false,renderQueued=false;
 var observer=new MutationObserver(queueRender);
 var observing=false;

 var style=document.createElement('style');
 style.id=styleId;
 style.textContent=
  '.'+hostClass+'{position:relative}'+
  '.'+avatarDot+','+'.'+menuDot+'{width:10px;height:10px;border-radius:50%;background:#42d77d;flex:none}'+
  '.'+avatarDot+'{position:absolute;top:0;right:0;pointer-events:none;z-index:2;box-shadow:0 0 0 2px rgba(0,0,0,.4)}'+
  '.'+hostClass+':has(.pluginUpdateNotifierBadge) > .'+avatarDot+'{right:14px}'+
  '.'+menuDot+'{display:inline-block;margin-inline-start:10px}';
 document.head.appendChild(style);

 function badge(parent,name,show) {
  var dot=parent.querySelector('.'+name);
  if(dot&&!show)dot.remove();
  if(!dot&&show){
   dot=document.createElement('span');
   dot.className=name;
   dot.setAttribute('aria-hidden','true');
   parent.appendChild(dot);
  }
 }

 function menuItem(anchor) {
  var entry=document.createElement('a');
  entry.className=anchor.className+' '+itemClass;
  entry.href=url;
  entry.setAttribute('role','menuitem');
  entry.tabIndex=-1;

  var iconWrap=document.createElement('div'),sourceIcon=anchor.querySelector('.MuiListItemIcon-root');
  if(sourceIcon)iconWrap.className=sourceIcon.className;
  var icon=document.createElement('span');
  icon.className='material-icons';icon.textContent='settings_input_antenna';
  icon.setAttribute('aria-hidden','true');iconWrap.appendChild(icon);
  var labelWrap=document.createElement('div'),sourceText=anchor.querySelector('.MuiListItemText-root');
  if(sourceText)labelWrap.className=sourceText.className;
  var label=document.createElement('span'),sourceLabel=anchor.querySelector('.MuiListItemText-primary');
  if(sourceLabel)label.className=sourceLabel.className;
  label.textContent='Tuner Firmware';labelWrap.appendChild(label);
  entry.append(iconWrap,labelWrap);
  entry.addEventListener('click',function () {
   var backdrop=document.querySelector('#'+menuId+' .MuiBackdrop-root');
   if(backdrop)backdrop.click();
  });
  return entry;
 }

 function render() {
  var avatar=document.querySelector(avatarSelector),hasUpdate=authorized&&count>0;
  if(avatar){
   avatar.classList.toggle(hostClass,hasUpdate);
   badge(avatar,avatarDot,hasUpdate);
  }
  var menu=document.getElementById(menuId);
  if(menu){
   var item=menu.querySelector('.'+itemClass);
   if(item&&!authorized)item.remove();
   if(authorized){
    var anchor=menu.querySelector('a[href$="/dashboard"]');
    if(!item&&anchor){
     item=menuItem(anchor);
     anchor.parentNode.insertBefore(item,anchor);
    }
    if(item){
     badge(item,menuDot,hasUpdate);
     item.setAttribute('aria-label',hasUpdate?'Tuner Firmware, '+count+' '+(count===1?'device has':'devices have')+' an update':'Tuner Firmware');
    }
   }
  }
  if(hasUpdate&&!observing){
   observer.observe(document.body,{childList:true,subtree:true});
   observing=true;
  }else if(!hasUpdate&&observing){
   observer.disconnect();
   observing=false;
  }
 }

 function queueRender() {
  if(renderQueued)return;
  renderQueued=true;
  requestAnimationFrame(function(){renderQueued=false;render();});
 }

 function signedInId(client) {
  try{return client?.getCurrentUserId()||null;}catch(error){return null;}
 }

 function refresh() {
  var client=typeof ApiClient==='undefined'?null:ApiClient;
  var id=signedInId(client);
  if(id!==userId){
   userId=id;authorized=false;count=0;nextCheck=0;
   queueRender();
  }
  if(!id||document.hidden||pending||Date.now()<nextCheck)return;
  pending=true;
  nextCheck=Date.now()+60000;
  Promise.resolve(client.ajax({type:'GET',url:client.getUrl('SignalMonitor/FirmwareSummary'),dataType:'json'}))
   .then(function(data){
    if(id!==signedInId(client))return;
    count=Number.isInteger(data.AvailableCount)&&data.AvailableCount>0?data.AvailableCount:0;
    authorized=true;
    queueRender();
   },function(error){
    if(id!==signedInId(client))return;
    if([401,403,404].includes(error?.status??error?.statusCode)){
     authorized=false;count=0;nextCheck=Date.now()+900000;
     queueRender();
    }
   }).finally(function(){pending=false;});
 }

 document.addEventListener('click',function(event){
  if(event.target.closest?.(avatarSelector)){queueRender();refresh();}
 },true);
 document.addEventListener('visibilitychange',function(){if(!document.hidden){queueRender();refresh();}});
 window.addEventListener('hashchange',function(){queueRender();refresh();});
 window.addEventListener('signalmonitor-firmware-checked',function(){nextCheck=0;refresh();});
 setInterval(refresh,60000);
 refresh();
})();
