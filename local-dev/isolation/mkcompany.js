// Creates (once) company "Isolation Test Co" with a role holding every permission any company-2 role holds, and one user.
const {Client}=require(require("path").join(__dirname, "..", "node_modules", "pg"));
(async()=>{const c=new Client({host:"localhost",port:5433,user:"postgres",password:"postgres",database:"valuepulse"});await c.connect();
let co=(await c.query(`select "Id" from "Companies" where "Name"='Isolation Test Co'`)).rows[0];
if(!co){ co=(await c.query(`insert into "Companies"("Id","CreatedDate","Name","Status","Address","Note","Email","Phone") values ((select max("Id")+1 from "Companies"),now(),'Isolation Test Co','active','','tenant isolation tests (local only)','isolation@test.local','') returning "Id"`)).rows[0]; }
const B=co.Id;
// union of every permission held by any company-2 role
const all={}; for (const r of (await c.query(`select "Scopes" from "Roles" where "CompanyId"=2`)).rows) for (const [k,v] of Object.entries(r.Scopes||{})) all[k]=[...new Set([...(all[k]||[]),...v])];
let role=(await c.query(`select "Id" from "Roles" where "CompanyId"=$1 and "Name"='Isolation Superadmin'`,[B])).rows[0];
if(!role) role=(await c.query(`insert into "Roles"("Id","CompanyId","CreatedDate","Name","Status","Note","Scopes") values ((select max("Id")+1 from "Roles"),$1,now(),'Isolation Superadmin','active','',$2) returning "Id"`,[B,JSON.stringify(all)])).rows[0];
else await c.query(`update "Roles" set "Scopes"=$2 where "Id"=$1`,[role.Id,JSON.stringify(all)]);
// the role and user own themselves (old schema defaults pointed owners at a company-2 user)
let u=(await c.query(`select "Id" from "Users" where "Email"='attacker@isolation.test'`)).rows[0];
if(!u) u=(await c.query(`insert into "Users"("Id","CompanyId","Name","Email","Status","RoleId") values ((select max("Id")+1 from "Users"),$1,'Isolation Attacker','attacker@isolation.test','active',$2) returning "Id"`,[B,role.Id])).rows[0];
await c.query(`update "Roles" set "OwnerId"=$1 where "Id"=$2`,[u.Id,role.Id]);
for (const t of ["Companies","Users","Roles"]) { const s=(await c.query(`select pg_get_serial_sequence($1,$2) s`,[`"${t}"`,"Id"])).rows[0].s; if (s) await c.query(`select setval($1,(select max("Id") from "${t}"))`,[s]); }
console.log(JSON.stringify({company:B, role:role.Id, user:u.Id, scopes:Object.keys(all).length, perms:Object.values(all).flat().length}));
await c.end()})();
