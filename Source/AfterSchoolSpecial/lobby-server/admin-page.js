export const ADMIN_PAGE = `<!doctype html>
<html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>After School Special · Moderation</title>
<style>
*{box-sizing:border-box}body{background:#131427;color:#faf8ff;font:16px/1.5 system-ui;margin:auto;max-width:960px;padding:24px}
h1,h2,h3,p{margin:8px 0}h1{letter-spacing:-1px}h2{font-size:21px}small,.meta{color:#c5c6df}strong{color:#ffda66}button,input{border:1px solid #505477;border-radius:6px;background:#303451;color:white;padding:10px;font:inherit;margin:3px;max-width:100%}
button{cursor:pointer;font-weight:600}button:hover,button.active{color:#131427;background:#ffdc70}button.danger{color:#ffacbb;background:#502537}
input{background:#101125;width:min(430px,100%)}section,article{background:#20223d;padding:16px;border-radius:12px;margin:12px 0;overflow-wrap:anywhere}
article{border:1px solid #414466}article article{background:#16182e}code{color:#94ddff}pre{white-space:pre-wrap;overflow-wrap:anywhere}#status{color:#ffcc84}
</style>
<header><strong>CLASS OF ’09 / AFTER SCHOOL SPECIAL</strong><h1>Moderation</h1></header>
<form id="login"><input id="token" type="password" placeholder="Admin token" aria-label="Admin token" required><button>Load</button><button type="button" id="logout">Sign out</button></form>
<p id="status" role="status"></p>
<main hidden id="app">
<form id="search"><input type="search" aria-label="Search players" id="query" placeholder="Current name, previous name or player ID"><button>Search players</button></form>
<nav><button data-view="reports">Reports</button><button data-view="bans">Active bans</button><button data-view="players">Players</button></nav>
<div id="content"></div></main>
<script>
const $=id=>document.getElementById(id);
const esc=v=>String(v??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const date=v=>v?new Date(v).toLocaleString():'Earlier record';
const until=v=>v?'Until '+date(v):'Permanent';
const sections={names:'Names',messages:'Chat · 30 days',reports:'Reports',bans:'Ban history'};
let token='',view='reports',pid='',section='names',offset=0,query='',serial=0;
async function api(path,data){
 const r=await fetch('/admin/'+path,{method:'POST',headers:{Authorization:'Bearer '+token,'Content-Type':'application/json'},body:JSON.stringify(data||{}),cache:'no-store'});
 if(!r.ok) throw Error(r.status===401?'Check the admin token.':'Request failed ('+r.status+').');
 return r.json();
}
const player=p=>'<button data-player="'+esc(p.pid)+'">'+esc(p.name||'Unknown name')+' · <code>'+esc(p.pid)+'</code></button>';
const actions=id=>[ [24,'Ban 24 h'],[168,'Ban 7 days'],[0,'Ban for good'] ].map(([h,label])=>'<button class="danger" data-ban="'+esc(id)+'" data-hours="'+h+'">'+label+'</button>').join('');
function report(r){
 return '<article><strong>'+ (r.dismissed?'Dismissed':r.key?'Open':'Recorded')+'</strong> · '+date(r.at)+'<p>Reported '+player(r.target)+' by '+player(r.reporter)+'</p><small>'+esc(r.room||'Room unknown')+'</small><p>'+esc(r.reason)+'</p><details><summary>Conversation ('+r.lines.length+')</summary><pre>'+r.lines.map(l=>esc((l.system?'*':l.from+' · '+l.pid)+ '  '+l.text)).join('\\n')+'</pre></details>'+(r.key?actions(r.target.pid)+'<button data-dismiss="'+esc(r.key)+'">Dismiss</button>':'')+'</article>';
}
function historyRow(r){
 if(section==='reports')return '<h3>'+(r.target.pid===pid?'Report against this player':'Report submitted by this player')+'</h3>'+report(r);
 if(section==='names')return '<article><b>'+esc(r.name)+'</b> · '+date(r.seen)+'</article>';
 if(section==='messages')return '<article><small>'+date(r.at)+' · '+esc(r.room)+'</small><p><b>'+esc(r.name)+'</b> '+esc(r.body)+'</p></article>';
 return '<article><strong>'+esc(r.action)+'</strong> · '+date(r.at)+(r.action==='Ban'?' · '+until(r.expires):'')+'<p>'+esc(r.reason)+'</p></article>';
}
async function render(){
 const ticket=++serial;
 $('status').textContent='Loading…';
 $('content').replaceChildren();
 document.querySelectorAll('nav button').forEach(b=>b.classList.toggle('active',b.dataset.view===view));
 let rows,head='',draw,page=false;
 if(view==='profile'){
  const p=await api('profile',{pid,section,offset});
  head='<section><h2>'+esc(p.name||'Unknown name')+'</h2><code>'+esc(p.pid)+'</code><p>'+actions(p.pid)+'</p></section>'+Object.entries(sections).map(([k,v])=>'<button class="'+(section===k?'active':'')+'" data-section="'+k+'">'+v+'</button>').join('');
  rows=p.rows;draw=historyRow;page=true;
 }else if(view==='players'){
  rows=await api('search',{q:query,offset});page=true;head='<h2>'+(query?'Matches for “'+esc(query)+'”':'Player directory')+'</h2>';
  draw=p=>'<article>'+player(p)+(query&&p.matched&&p.matched!==p.name?' Matched '+esc(p.matched):'')+'</article>';
 }else if(view==='reports'){
  rows=await api('reports');head='<h2>Open reports · latest 200</h2>';draw=report;
 }else{
  rows=await api('bans');head='<h2>Active bans</h2>';draw=b=>'<article>'+player(b)+'<p>'+until(b.until)+' · '+esc(b.reason)+'</p><button data-unban="'+esc(b.pid)+'">Unban</button></article>';
 }
 if(ticket!==serial)return;
 $('status').textContent='';
 $('content').innerHTML=head+(rows.length?rows.slice(0,page?50:rows.length).map(draw).join(''):'<p>No matching records.</p>')+(page&&offset?'<button data-step="-50">Previous</button>':'')+(page&&rows.length>50?'<button data-step="50">Next</button>':'');
}
function error(e){$('status').textContent=e.message}
function reset(){serial++;token='';$('app').hidden=true;$('content').replaceChildren();$('query').value='';$('status').textContent='';query='';offset=0;view='reports'}
$('logout').onclick=()=>{reset();$('token').value=''};
$('login').onsubmit=async e=>{
 e.preventDefault();reset();token=$('token').value;$('token').value='';
 const ticket=serial;
 try{
 $('status').textContent='Loading moderation records…';
 while(ticket===serial && !(await api('import')).done){}
 if(ticket!==serial)return;
 $('app').hidden=false;await render();
 }catch(e){reset();error(e)}
};
$('search').onsubmit=e=>{e.preventDefault();query=$('query').value.trim();view='players';offset=0;render().catch(error)};
$('app').onclick=async e=>{
 const b=e.target.closest('button');if(!b||b.form)return;
 const d=b.dataset;
 try{
 if(d.ban){
 const reason=prompt('Ban '+d.ban+' '+(+d.hours?'for '+d.hours+' hours':'permanently')+'? Enter a reason.');
 if(reason===null)return;
 await api('ban',{pid:d.ban,hours:Number(d.hours),reason});view='bans';
 }else if(d.unban){if(!confirm('Unban '+d.unban+'?'))return;await api('unban',{pid:d.unban})}
 else if(d.dismiss)await api('reports/delete',{key:d.dismiss});
 else if(d.view){view=d.view;query='';$('query').value=''}
 else if(d.player){view='profile';pid=d.player;section='names'}
 else if(d.section)section=d.section;
 offset=d.step?Math.max(0,offset+Number(d.step)):0;
 if(token)await render();
 }catch(e){error(e)}
};
</script></html>`;
