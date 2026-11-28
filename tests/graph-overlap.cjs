const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const html=fs.readFileSync(require('node:path').join(__dirname,'../src/config.html'),'utf8');
const code=html.slice(html.indexOf('function graph(samples)'),html.indexOf('function render(data)'));
let paths=[],points=[],color;const ctx={beginPath(){points=[];},moveTo(x,y){points.push([x,y]);},lineTo(x,y){points.push([x,y]);},stroke(){paths.push({color,points});},set strokeStyle(v){color=v;}};
const context={element:()=>({setAttribute(){},getContext:()=>ctx}),Math};vm.runInNewContext(code,context);
function plot(sample){paths=[];context.graph([sample,sample]);return paths.slice(-3).map(p=>p.points[0][1]);}
const sample={Strength:100,Quality:100,Symbol:100};assert.deepEqual(plot(sample),[6.5,10,13.5]);assert.deepEqual(sample,{Strength:100,Quality:100,Symbol:100});
assert.deepEqual(plot({Strength:80,Quality:60,Symbol:100}),[34,58,10]);
assert.deepEqual(plot({Strength:100,Quality:100,Symbol:90}),[8.25,11.75,22]);
assert.deepEqual(plot({Strength:0,Quality:0,Symbol:0}),[126.5,130,133.5]);
console.log('Overlapping lines separate at 100% and 0%; distinct readings and source data remain unchanged.');
