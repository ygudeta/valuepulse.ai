// Local only: creates "Promotion Target (prod)" — a company standing in for a production environment — with an admin
// (admin@promotion.test, every permission company 2's roles have) and a copy of the Thrombosis PostgreSQL connection.
// Then: sync its catalog (POST /jobs/trigger-job as that admin) and run promotion_test.py.
const {Client}=require(require("path").join(__dirname, "..", "node_modules", "pg"));
(async()=>{const c=new Client({host:"localhost",port:5433,user:"postgres",password:"postgres",database:"valuepulse"});await c.connect();
let co=(await c.query(`select "Id" from "Companies" where "Name"=$$Promotion Target (prod)$$`)).rows[0];
if(!co) co=(await c.query(`insert into "Companies"("Id","CreatedDate","Name","Status","Address","Note","Email","Phone","Departments") select max("Id")+1,now(),$$Promotion Target (prod)$$,$$active$$,$$$$,$$stands in for a production environment (local only)$$,$$prod@promotion.test$$,$$$$,(select "Departments" from "Companies" where "Id"=2) from "Companies" returning "Id"`)).rows[0];
const P=co.Id;
const all={}; for (const r of (await c.query(`select "Scopes" from "Roles" where "CompanyId"=2`)).rows) for (const [k,v] of Object.entries(r.Scopes||{})) all[k]=[...new Set([...(all[k]||[]),...v])];
let role=(await c.query(`select "Id" from "Roles" where "CompanyId"=$1 and "Name"=$$Prod admin$$`,[P])).rows[0];
if(!role) role=(await c.query(`insert into "Roles"("Id","CompanyId","CreatedDate","Name","Status","Note","Scopes") select max("Id")+1,$1,now(),$$Prod admin$$,$$active$$,$$$$,$2 from "Roles" returning "Id"`,[P,JSON.stringify(all)])).rows[0];
let u=(await c.query(`select "Id" from "Users" where "Email"=$$admin@promotion.test$$`)).rows[0];
if(!u) u=(await c.query(`insert into "Users"("Id","CompanyId","Name","Email","Status","RoleId","Kind") select max("Id")+1,$1,$$Prod Admin$$,$$admin@promotion.test$$,$$active$$,$2,$$person$$ from "Users" returning "Id"`,[P,role.Id])).rows[0];
await c.query(`update "Roles" set "OwnerId"=$1 where "Id"=$2`,[u.Id,role.Id]);
let conn=(await c.query(`select "Id" from "Connections" where "CompanyId"=$1`,[P])).rows[0];
if(!conn){ const cols=(await c.query(`select column_name from information_schema.columns where table_name=$$Connections$$ and column_name not in ($$Id$$,$$CompanyId$$,$$Name$$,$$OwnerId$$)`)).rows.map(r=>`"${r.column_name}"`).join(",");
  conn=(await c.query(`insert into "Connections"("CompanyId","Name","OwnerId",${cols}) select $1,$$Thrombosis · PostgreSQL (prod)$$,$2,${cols} from "Connections" where "Id"=20 returning "Id"`,[P,u.Id])).rows[0]; }
for (const t of ["Companies","Users","Roles","Connections"]) { const s=(await c.query(`select pg_get_serial_sequence($1,$2) s`,[`"${t}"`,"Id"])).rows[0].s; if (s) await c.query(`select setval($1,(select max("Id") from "${t}"))`,[s]); }
console.log(JSON.stringify({company:P, role:role.Id, user:u.Id, connection:conn.Id})); await c.end()})();
