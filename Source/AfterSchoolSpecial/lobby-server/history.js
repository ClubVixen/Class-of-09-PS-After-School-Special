// Only public player IDs and display data belong here. Never store client keys or addresses.
const DAY = 86400000;
export class History {
  constructor(sql) {
    this.run = (q,...params) => Array.from(sql.exec(q,...params));
    this.run("CREATE TABLE IF NOT EXISTS aliases(pid TEXT,name TEXT,seen INTEGER,PRIMARY KEY(pid,name))");
    this.run("CREATE TABLE IF NOT EXISTS messages(id INTEGER PRIMARY KEY,pid TEXT,name TEXT,at INTEGER,room TEXT,body TEXT)");
    this.run("CREATE INDEX IF NOT EXISTS by_sender ON messages(pid,id)");
    this.run("CREATE INDEX IF NOT EXISTS by_age ON messages(at)");
    this.run("CREATE TABLE IF NOT EXISTS cases_log(k TEXT PRIMARY KEY,pid TEXT,reporter TEXT,at INTEGER,record TEXT,dismissed INTEGER DEFAULT 0)");
    this.run("CREATE TABLE IF NOT EXISTS sanctions(k TEXT PRIMARY KEY,pid TEXT,at INTEGER,action TEXT,reason TEXT,expires INTEGER)");
    this.run("CREATE INDEX IF NOT EXISTS by_target ON cases_log(pid,at)");
    this.run("CREATE INDEX IF NOT EXISTS by_reporter ON cases_log(reporter,at)");
    this.run("CREATE INDEX IF NOT EXISTS by_player ON sanctions(pid,at)");
  }
  seen(pid,name,at) {
    if(!pid || !name)return;
    this.run("INSERT INTO aliases VALUES(?,?,?) ON CONFLICT(pid,name) DO UPDATE SET seen=max(seen,excluded.seen)",pid,name,at);
  }
  chat(line,room) {
    this.run("INSERT INTO messages(pid,name,at,room,body) VALUES(?,?,?,?,?)",line.pid,line.from,line.at,room,line.text);
  }
  prune(now) {this.run("DELETE FROM messages WHERE at < ?",now-30*DAY)}
  report(key,r) {
    for(const p of [r.target,r.reporter])this.seen(p.pid,p.name,r.at);
    for(const l of r.lines||[])if(l.pid)this.seen(l.pid,l.from,l.at||r.at);
    this.run("INSERT OR IGNORE INTO cases_log(k,pid,reporter,at,record) VALUES(?,?,?,?,?)",key,r.target.pid,r.reporter.pid,r.at,JSON.stringify(r));
  }
  sanction(pid,b,action="Ban") {
    this.run("INSERT OR IGNORE INTO sanctions VALUES(?,?,?,?,?,?)",pid+":"+action+":"+b.at,pid,b.at,action,b.reason||"",b.until||0);
  }
  name(pid) {return this.run("SELECT name FROM aliases WHERE pid=? ORDER BY seen DESC,rowid DESC LIMIT 1",pid)[0]?.name||null}
  search(q,offset) {
    return this.run(`WITH people AS (SELECT pid FROM aliases UNION SELECT pid FROM sanctions UNION SELECT pid FROM cases_log)
      SELECT p.pid,(SELECT name FROM aliases a WHERE a.pid=p.pid ORDER BY seen DESC,rowid DESC LIMIT 1) name,
      (SELECT group_concat(name,', ') FROM aliases a WHERE a.pid=p.pid AND instr(lower(name),lower(?))>0) matched
      FROM people p WHERE instr(p.pid,lower(?))>0 OR EXISTS (SELECT 1 FROM aliases a WHERE a.pid=p.pid AND instr(lower(name),lower(?))>0)
      ORDER BY (p.pid=lower(?)) DESC,lower(name),p.pid LIMIT 51 OFFSET ?`,q,q,q,q,offset);
  }
  profile(pid,section,offset,now) {
    const queries={
      names:["SELECT name,seen FROM aliases WHERE pid=? ORDER BY seen DESC,rowid DESC",pid],
      messages:["SELECT name,at,room,body FROM messages WHERE pid=? AND at>=? ORDER BY id DESC",pid,now-30*DAY],
      reports:["SELECT record,dismissed FROM cases_log WHERE pid=? OR reporter=? ORDER BY at DESC,k DESC",pid,pid],
      bans:["SELECT at,action,reason,expires FROM sanctions WHERE pid=? ORDER BY at DESC,rowid DESC",pid]
    };
    const [sql,...args]=queries[section];
    const rows=this.run(sql+" LIMIT 51 OFFSET ?",...args,offset);
    return {pid,name:this.name(pid),rows:section==="reports"?rows.map(r=>({...JSON.parse(r.record),dismissed:r.dismissed})):rows};
  }
}
