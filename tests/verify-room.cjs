// Run the actual wallpaper, with signed fixture replies, no service calls.
const {chromium}=require('playwright'),fs=require('node:fs'),path=require('node:path'),{pathToFileURL}=require('node:url');
const assert=require('node:assert/strict'),{createHmac,randomBytes}=require('node:crypto');
const base=pathToFileURL(path.join(process.argv[2]||path.resolve(__dirname,'../../visual'),'index.html')).href;
const dest=process.env.CT003_UI_PREVIEW;
const people=['安比','妮可','艾莲','叶瞬光','艾尔妲 · 挽昼','林德薇恩 · 挽昼','德蕾琪娜 · 挽昼','知更鸟','赛维里安'].map((name,i)=>({name,id:'p'+i,live:i===0,audio:true}));
(async()=>{
 const browser=await chromium.launch({channel:'chrome',headless:true,chromiumSandbox:true,args:['--disable-gpu','--mute-audio']});
 try{
 for(const [view,w,h] of [['room',1024,640],['desk',1280,720],['desk',1920,1080],['room',1366,768],['desk',2160,1440]]){
  const key=randomBytes(16).toString('hex'),steps=[],errors=[],name=view+w;
  const page=await browser.newPage({viewport:{width:w,height:h}});
  const $=s=>page.locator(s),ui=id=>$('#fairy-'+id),dev=id=>$('[data-device='+id+']');
  page.setDefaultTimeout(6000);page.on('pageerror',e=>errors.push(e.message));
  let contact=null,notes=[],volume=100;
  await page.route(/^https?:\/\//,async route=>{
   if(!route.request().url().includes('127.0.0.1:47383/ct003/input'))return route.abort();
   const [header,body]=route.request().postData().split('\n'),cmd=JSON.parse(body);
   steps.push(cmd);
   const pkt={ready:true,generation:'desk',phase:'idle',editing:false,edit:0,rows:1,chars:0,delta:'',webAvailable:true,tts:true,mic:true,recent:1,canDial:true,contacts:people};
   if(cmd.op==='device'){
     if(cmd.action==='gain')volume=cmd.gain;
     if(cmd.action==='add')notes.push({id:'one',title:cmd.text,due:cmd.due});
     if(cmd.action==='finish')notes=[];
     Object.assign(pkt,{notes,volume,sent:true});
   }
   if(cmd.dial)contact=people.find(p=>p.id===cmd.dial);
   if(cmd.op==='hangup'||cmd.op==='close')contact=null;
   if(contact)Object.assign(pkt,{phase:cmd.dial?'dialing':'original',contact,meter:[22,46,54,29,89,77,61,32,98,22,78,42,42,5],recordingText:'师姐在呢，慢慢说。'});
   const data=Buffer.from(JSON.stringify(pkt)),tag=createHmac('sha256',key).update('result.'+header.slice(0,49)+'\n').update(data).digest();
   return route.fulfill({status:200,headers:{'Content-Type':'application/octet-stream','Access-Control-Allow-Origin':'*','Content-Length':String(data.length+tag.length)},body:Buffer.concat([tag,data])});
  });
  const snap=async label=>{
    await page.mouse.move(6,6);await page.waitForTimeout(460);
    if(dest&&[1920,1366,2160].includes(w))await page.screenshot({path:path.join(dest,name+'-'+label+'.png')});
  };
  await page.goto(base+'#'+view+'-fairy');
  await page.waitForFunction(()=>document.documentElement.dataset.workshopReady==='true');
  await page.evaluate(k=>window.wallpaperPropertyListener.applyUserProperties({ct003input:{value:k}}),key);
  const controls=await page.evaluate(()=>[...document.querySelectorAll('.ct-target')].map(e=>{
    const b=e.getBoundingClientRect();return [e.dataset.device,document.elementFromPoint(b.x+b.width/2,b.y+b.height/2)===e];
  }));
  assert.ok(controls.every(k=>k[1]),JSON.stringify(controls));
  await dev('phone').click();await ui('directory').waitFor();
  assert.ok(!await ui('input').isVisible());
  assert.ok(await page.evaluate(()=>{
    const b=document.getElementById('fairy-directory').getBoundingClientRect();
    return [...document.querySelectorAll('.workshop-glass,[data-device=clock]')].every(e=>{
      const r=e.getBoundingClientRect();
      return !r.width||b.right<=r.left||b.left>=r.right||b.bottom<=r.top||b.top>=r.bottom;
    });
  }),'the contact list avoids the eye and clock');
  await $('.ct-star').nth(3).click();await snap('directory');
  await $('#fairy-directory header').getByText('收藏').click();assert.equal(await $('.ct-dial').count(),1);
  await page.getByTitle('呼叫叶瞬光').click();
  await $('.ct-tube.on').first().waitFor();await snap('call');
  assert.ok(!await ui('input').isVisible());assert.equal(await ui('caption').textContent(),'师姐在呢，慢慢说。');
  await dev('phone').click();await ui('line').waitFor({state:'hidden'});
  await dev('phone').click();await $('#fairy-directory header').getByText('最近').click();
  assert.match(await ui('contacts').innerText(),/叶瞬光/);await page.mouse.click(5,5);
  await $('.workshop-tray:visible').dblclick();await ui('input').waitFor();
  assert.deepEqual(await page.evaluate(()=>[...document.querySelectorAll('#fairy-input > button:not([hidden])')].map(e=>e.id)),['fairy-tools','fairy-mic','fairy-send']);
  await ui('tools').click();await snap('tools');await ui('tools').click();
  await ui('draft').fill('/提醒 明天 9:00 交作业');await ui('draft').press('Enter');
  await page.waitForFunction(()=>document.getElementById('fairy-draft').value==='');
  assert.equal(notes[0].title,'交作业');assert.ok(!steps.some(c=>c.op==='send'&&!c.dial));
  await page.mouse.click(5,5);await dev('clock').click();
  await $('.ct-note').waitFor();await snap('clock');await $('.ct-note').click();
  await $('.ct-note').waitFor({state:'hidden'});assert.equal(notes.length,0);
  await dev('music').click();await $('.ct-play').click();await page.waitForTimeout(130);
  assert.ok(steps.some(x=>x.action==='playpause'));
  await dev('audio').click();await $('.ct-level').getByText('100%').waitFor();
  await $('.ct-panel').getByText('−',{exact:true}).click();await $('.ct-level').getByText('90%').waitFor();
  assert.equal(volume,90);
  await $('.ct-panel').getByText('随时间').click();assert.equal(await $('.ct-light').getAttribute('data-tone'),'原画');
  await snap('audio');
  await $('.ct-panel').getByText(/主动来电/).click();
  await $('.ct-list .ct-toggle').first().waitFor();
  assert.equal(await $('.ct-toggle').first().getAttribute('aria-pressed'),'false');
  await $('.ct-panel').getByText('预览来电提示').click();await snap('incoming');await $('.ct-answer').click();
  assert.equal(steps.filter(s=>s.op==='send').length,1);
  await page.evaluate(()=>window.workshopRoom.packet({searchStatus:'pending',reading:true}));await snap('search');
  assert.match(await $('.ct-web').innerText(),/正在阅读网页/);
  await page.evaluate(()=>window.workshopRoom.packet({searchStatus:'read',sources:[{},{}]}));
  assert.match(await $('.ct-web').innerText(),/2 条来源/);
  if(w===1920){
    // Accelerate wall time, leaving the animation clock and signed reply checks alone.
    await page.evaluate(()=>{
      const NativeDate=Date;
      window.ctTime=+new Date(2030,3,20,12,0);
      window.Date=class extends NativeDate{
        constructor(...args){super(...(args.length?args:[window.ctTime]));}
        static now(){return window.ctTime;}
      };
    });
    await dev('audio').click();await $('.ct-panel').getByText(/主动来电/).click();
    await $('.ct-list .ct-toggle').nth(3).click();await $('.ct-toggle').first().click();
    await $('.ct-close').click();
    const jump=async (day,hour,mins=0)=>page.evaluate(([d,h,m])=>window.ctTime=+new Date(2030,3,d,h,m),[day,hour,mins]);
    await jump(20,23);await page.waitForTimeout(1200);
    await jump(20,23,2);await page.waitForTimeout(1200);
    assert.ok(!await $('.ct-ring').isVisible(),'quiet hours');
    await jump(21,11);await page.waitForTimeout(1250);await jump(21,11,3);
    await $('.ct-ring').waitFor();
    assert.match(await $('.ct-ring').innerText(),/叶瞬光/);await $('.ct-decline').click();
    assert.equal(steps.filter(c=>c.op==='send').length,1,'reject never dials or asks a model');
    await jump(21,11,6);await page.waitForTimeout(1200);
    assert.ok(!await $('.ct-ring').isVisible(),'cooldown');
    await jump(21,18);await page.waitForTimeout(1300);await jump(21,18,2);
    await $('.ct-ring').waitFor();await $('.ct-answer').click();
    await ui('line').waitFor();assert.equal(steps.filter(c=>c.op==='send').length,2);
    await dev('phone').click();await ui('line').waitFor({state:'hidden'});
    await dev('audio').click();await $('.ct-panel').getByText(/主动来电/).click();
    await $('.ct-toggle').first().click();await $('.ct-back').click();
    await $('.ct-panel').getByText(/陪伴与免打扰/).click();await $('.ct-toggle').first().click();
    await $('.ct-close').click();
    await page.evaluate(()=>window.workshopRoom.remember('我明天有一个面试，准备好了。'));
    await jump(22,17);await page.waitForTimeout(1250);await jump(22,17,1);
    await page.waitForFunction(()=>document.querySelector('.ct-toast').textContent.includes('面试'));
    assert.equal(steps.filter(c=>c.op==='send').length,2,'local care never asks model');
    assert.ok(!await page.evaluate(()=>localStorage.getItem('ct003.desk.1').includes('准备好了')));
    console.log('PASS quiet hours, caller permission, cooldown, reject, accept, local next-day follow-up');
  }
  assert.deepEqual(errors,[]);console.log('PASS '+name+' desk actions, call, captions, local notes, playback, volume, lighting, search, consent');
  await page.close();
 }
 }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
