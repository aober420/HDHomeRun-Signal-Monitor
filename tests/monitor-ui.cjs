const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
class Node {constructor(tag){this.tagName=tag;this.children=[];this.listeners={};this.style={};this.textContent='';}appendChild(n){this.children.push(n);return n;}replaceChildren(){this.children=[];}setAttribute(){}addEventListener(k,f){this.listeners[k]=f;}focus(){this.focused=true;}select(){this.selected=true;}getContext(){return {beginPath(){},moveTo(){},lineTo(){},stroke(){}};}}
const nodes=Object.fromEntries(['#signalDevices','#signalStatus','#tunerUrls','#freeGuideForm','#monitorTunersTab','#monitorFirmwareTab','#monitorTuners','#monitorFirmware','#firmwareRefresh','#firmwareStatus','#firmwareDevices','#firmwareChangelog','#firmwareCopyChangelog','#firmwareChangelogStatus','#firmwareChangelogAddress','#firmwareChangelogUrl'].map(k=>[k,new Node()]));
const page=new Node();page.querySelector=k=>nodes[k];let nextPoll,data,firmware;const requests=[];
const window={location:{hash:''},listeners:{},addEventListener(key,callback){this.listeners[key]=callback;},removeEventListener(key){delete this.listeners[key];},dispatchEvent(){}};
const navigator={};
const context={document:{hidden:false,querySelector:()=>page,createElement:tag=>new Node(tag)},window,navigator,Event,URLSearchParams,Map,Set,Date,Math,setTimeout:f=>(nextPoll=f,1),clearTimeout:()=>nextPoll=null,ApiClient:{getPluginConfiguration:async()=>({}),getUrl:s=>s,ajax:async({url})=>{requests.push(url);return url.endsWith('/Firmware')?firmware:data;}},Dashboard:{}};
const script=fs.readFileSync(require('node:path').join(__dirname,'../src/config.html'),'utf8').match(/<script type="text\/javascript">([\s\S]*?)<\/script>/)[1];vm.runInNewContext(script,context);
const text=n=>n.textContent+' '+n.children.map(text).join(' ');
async function poll(tuner,scan){data={UpdatedAt:new Date().toISOString(),Devices:[{Address:'tuner',Tuners:[tuner],Scan:scan}]};if(nextPoll)await nextPoll();else{page.listeners.pageshow();await new Promise(setImmediate);}return text(nodes['#signalDevices']).replace(/\s+/g,' ');}
(async()=>{
 let output=await poll({Resource:'tuner0',Channel:null,Frequency:533000000,Strength:0,Quality:0,Symbol:0,StreamingRateMbps:null},{InProgress:true,Progress:42,Found:12});
 assert.match(output,/scan in progress/i);assert.match(output,/42%/);assert.match(output,/Frequency 533\.000 MHz/);assert.match(output,/Signal strength 0%/);assert.doesNotMatch(output,/Idle|Reception errors/);
 output=await poll({Resource:'tuner0',Channel:null,Strength:75,Quality:60,Symbol:100,StreamingRateMbps:null},null);assert.match(output,/Signal strength 75%/);assert.doesNotMatch(output,/Idle/);
 output=await poll({Resource:'tuner0',Channel:null,Strength:null,Quality:null,Symbol:null,StreamingRateMbps:null},{InProgress:true,Progress:null,Found:null});assert.match(output,/not reporting reception measurements/);assert.doesNotMatch(output,/Signal strength 0%|Idle/);
 const playing={Resource:'tuner0',Channel:'32.1',Name:'FOX',Frequency:533000000,ProgramNumber:3,ModulationLock:'8VSB',Strength:80,Quality:65,Symbol:50};
 output=await poll({...playing,StreamingRateMbps:7.43},null);assert.match(output,/32\.1 FOX Frequency 533\.000 MHz Program Number 3 Modulation Lock 8VSB Streaming Rate 7\.430 Mbps/);assert.match(output,/Reception errors detected/);
 output=await poll({...playing,StreamingRateMbps:null},null);assert.match(output,/Streaming Rate Unavailable/);
 assert.ok(requests.every(url=>url==='SignalMonitor/Signal'));
 firmware={UpdatedAt:new Date().toISOString(),Devices:[
  {Name:'FLEX 4K',Model:'HDFX-4K',Address:'flex.example',InstalledVersion:'20261204',AvailableVersion:null},
  {Name:'CONNECT',Model:'HDHR4-2US',Address:'connect.example',InstalledVersion:'20261204',AvailableVersion:'20261208',UpdatePageUrl:'http://connect.example/'},
  {Name:'FLEX 4K',Model:'HDFX-4K',Address:'other-flex.example',InstalledVersion:'20261107',AvailableVersion:'20261204',UpdatePageUrl:'http://other-flex.example/'}
 ],Releases:{'20261208':[{Text:'HDHR4 models:',IsCategory:true},{Text:'Playback fix',IsCategory:false}]}};
 nodes['#monitorFirmwareTab'].listeners.click();await new Promise(setImmediate);
 assert.equal(nextPoll,null);assert.equal(nodes['#monitorTuners'].hidden,true);
 const firmwareText=text(nodes['#firmwareDevices']).replace(/\s+/g,' ');
 assert.match(firmwareText,/FLEX 4K HDFX-4K · flex\.example Current firmware: 20261204 No update reported/);
 assert.match(firmwareText,/CONNECT HDHR4-2US · connect\.example Current firmware: 20261204 Update available: 20261208 Open tuner update page Copy link Tuner URL Patch notes for 20261208/);
 assert.match(firmwareText,/Playback fix/);
 const cards=nodes['#firmwareDevices'].children;
 const toolbar=card=>card.children.find(child=>child.className==='firmware-toolbar');
 assert.deepEqual(cards.map(card=>toolbar(card)?.children.find(child=>child.tagName==='a')?.href),
  [undefined,'http://connect.example/','http://other-flex.example/']);
 nodes['#firmwareRefresh'].listeners.click();await new Promise(setImmediate);
 assert.deepEqual(requests.slice(-2),['SignalMonitor/Firmware','SignalMonitor/Firmware']);
 nodes['#monitorTunersTab'].listeners.click();await new Promise(setImmediate);
 assert.equal(nodes['#monitorFirmware'].hidden,true);assert.equal(typeof nextPoll,'function');
 page.listeners.pagehide();assert.equal(nextPoll,null);
 window.location.hash='#/configurationpage?name=signalmonitor&tab=firmware';
 page.listeners.pageshow();await new Promise(setImmediate);
 assert.equal(nodes['#monitorFirmware'].hidden,false);
 assert.equal(requests.at(-1),'SignalMonitor/Firmware');
 assert.equal(nextPoll,null);
 assert.equal(nodes['#firmwareDevices'].children[1].children.find(child=>child.tagName==='details')?.open,true);

 const changelog=nodes['#firmwareChangelog'];
 changelog.href='https://www.silicondust.com/support/downloads/firmware-changelog.html';
 let prevented=false,opened;
 const click={preventDefault(){prevented=true;}};
 const [,connect,flex]=nodes['#firmwareDevices'].children;
 const [connectLink,connectCopy]=toolbar(connect).children;
 const [flexLink,flexCopy]=toolbar(flex).children;
 const address=card=>card.children.find(child=>child.className==='firmware-copy-field');
 assert.equal(connectLink.target,'_blank');
 connectLink.listeners.click(click);
 assert.equal(prevented,false);
 changelog.listeners.click(click);
 assert.equal(prevented,false);
 window.ReactNativeWebView={};
 await connectLink.listeners.click(click);
 assert.equal(prevented,true);
 assert.equal(address(connect).hidden,false);
 delete window.ReactNativeWebView;
 window.NativeShell={openUrl(...args){opened=args;}};
 for(const link of [connectLink,flexLink]){
  prevented=false;
  link.listeners.click(click);
  assert.equal(prevented,true);
  assert.deepEqual(opened,[link.href,'_blank']);
 }
 assert.equal(address(connect).hidden,true);
 prevented=false;
 changelog.listeners.click(click);
 assert.equal(prevented,true);
 assert.deepEqual(opened,[changelog.href,'_blank']);
 for(const shell of [{},{openUrl:()=>false},{openUrl:()=>Promise.reject(new Error('Unavailable'))},{openUrl(){throw new Error('Unavailable');}}]){
  window.NativeShell=shell;
  prevented=false;
  address(connect).hidden=true;
  connectLink.listeners.click(click);await new Promise(setImmediate);
  assert.equal(prevented,true);
  assert.equal(address(connect).hidden,false);
  assert.equal(address(connect).children[0].value,'http://connect.example/');
  assert.equal(address(connect).children[0].selected,true);
  assert.equal(address(flex).hidden,true);
 }
 window.NativeShell.openUrl=()=>false;
 changelog.listeners.click(click);await new Promise(setImmediate);
 assert.equal(nodes['#firmwareChangelogUrl'].value,changelog.href);
 assert.equal(nodes['#firmwareChangelogUrl'].selected,true);
 assert.equal(nodes['#firmwareChangelogAddress'].hidden,false);
 let copied;
 navigator.clipboard={writeText:async url=>{copied=url;}};
 await connectCopy.listeners.click();
 assert.equal(copied,'http://connect.example/');
 assert.equal(address(connect).hidden,true);
 await nodes['#firmwareCopyChangelog'].listeners.click();
 assert.equal(copied,changelog.href);
 assert.equal(nodes['#firmwareChangelogAddress'].hidden,true);
 delete navigator.clipboard;
 await flexCopy.listeners.click();
 assert.equal(address(flex).hidden,false);
 assert.equal(address(flex).children[0].value,'http://other-flex.example/');
 await nodes['#firmwareCopyChangelog'].listeners.click();
 assert.equal(nodes['#firmwareChangelogAddress'].hidden,false);

 page.listeners.pagehide();assert.equal(window.listeners.hashchange,undefined);
 console.log('Scan, playback, firmware tabs, patch notes, mobile browser handoff, copy fallback, and polling cleanup passed.');
})().catch(e=>{console.error(e);process.exitCode=1;});
