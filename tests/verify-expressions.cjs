'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
let ms=0;
const window={};
vm.runInNewContext(fs.readFileSync(path.join(__dirname,'../../visual/workshop-expressions.js'),'utf8'),
  {window,performance:{now:()=>ms}});
const face=window.workshopExpressions;
function sample(){return face.sample(ms/1000);}
function ask(text,mood,reply='我听见啦。'){
  face.idle();ms+=500;sample();face.begin(text);
  face.present(reply,'1',0,[],null,false);
  assert.equal(sample().mood,mood,text);
}
ask('我今天一点也不开心。','gentle');
ask('嗯…','gentle');
ask('我不太开心，你能陪陪我吗？','gentle','我在听。');
ask('哈哈，我没通过考试。','gentle');
ask('我之前不开心，不过现在好多了。','warm');
ask('好久不见！','warm');
ask('昨天没过，但是今天通过了！','joy');
ask('我现在好困','sleepy');
ask('我气死了','serious');
ask('你猜猜看','curious');
ask('不会吧！','surprise');
ask('把“不开心”翻译为英语','calm');
ask('我不生气了','warm');
ask('谢谢你，Fairy','warm');
ask('我今天没考好。','gentle','辛苦了，别急。');
ask('明天有空吗？','calm');
face.clear();ask('嗯','calm');
face.begin('好吧。');
face.present('我在。','a',0,[{at:0,mood:'gentle'}],0,true);
assert.equal(sample().mood,'gentle');
face.present('我在。','b',0,[{at:0,mood:'warm'}],0,true);
assert.equal(sample().mood,'warm');
face.present('我在。','c',0,[{at:0,mood:'unknown'}],0,true);
assert.equal(sample().mood,'calm');
const segments=[{at:0,mood:'gentle'},{at:4,mood:'joy'}];
function silent(){return face.present('先休息。太好啦！','d',0,segments,null,false);}
assert.ok(silent()>0 && sample().mood==='gentle');ms+=620;
assert.equal(silent(),0);assert.equal(sample().mood,'joy');
face.attend('search');assert.equal(sample().mode,'search');
face.clear();assert.equal(sample().mode,'idle');
console.log('PASS context fallback, contrast, negation, short follow-up, model priority, timeline and clear');
