'use strict';
// Exercise the release line breaker over a range of measured widths, even
// when a quoted sentence fits exactly and its closing punctuation arrives last.
const assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path');
const code=fs.readFileSync(path.resolve(__dirname,'../../visual/workshop-input.js'),'utf8');
const start=code.indexOf('  const segments=');
const end=code.indexOf('  function hideCaption()',start);
assert.ok(start>=0 && end>start);
const atWidth=new Function('lineWidth','pen',code.slice(start,end)+'\nreturn lineEnd;');
const pen={measureText:()=>({width:20})};
for(const line of ['他问「那你觉得最弱的是哪块？」我想听实话。','她说：“你直说没关系。”先听听。','提到《无声的周末》（第三册），我就想起你。','你问「他说『真的？！』」我点头。','今天的片尾曲……是你选的！','明天带上耳机🎧，听首新歌吧。']){
  for(let size=7;size<=22;size++){
    const split=atWidth(size*20,pen);
    let all='';
    for(let i=0;i<line.length;){
      const j=split(line,i);
      assert.ok(j>i && j<=line.length);
      const part=line.slice(i,j);
      assert.ok(!/^[」』”’》）】。！？，、；：…]/u.test(part),'orphan closer '+part+' width='+size);
      assert.ok(!/[「『“‘《（【]$/u.test(part),'orphan opener '+part+' width='+size);
      assert.ok([...part].length<=size,'overflow '+part);
      all+=part;i=j;
    }
    assert.equal(all,line);
  }
}
console.log('PASS quoted dialogue, parentheses, ellipses and emoji at 16 line widths');
