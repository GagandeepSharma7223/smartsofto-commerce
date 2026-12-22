// Operator-only access. Never invoked by smoke or full regression.
const {execFileSync}=require('node:child_process')
const fs=require('node:fs')
const path=require('node:path')
function credential(kind,backup){
  if(!['Admin','QaCustomer'].includes(kind)||backup&&!/^[a-f0-9]{40}$/.test(backup))throw Error('Invalid QA selection')
  const key='Bootstrap'+kind+'__Password'
  const target=fs.readFileSync(path.resolve(__dirname,'../../../scripts/commerce-target.sh'),'utf8').replaceAll('\r','')
  const script=`set -euo pipefail
export COMMERCE_TARGET=qa
${target}
verify_target
[[ $database == freshmooz_qa && $media == /var/lib/freshmooz-qa/product-media ]]
grep -Fxq "ProductMedia__RootPath=$media" "$envfile"
[[ $("${'\u0024'}{db[@]}" -Atc 'SELECT "Id" FROM "Tenants"') == 1 ]]
[[ $("${'\u0024'}{db[@]}" -Atc "SELECT count(*) FROM \\"Orders\\" WHERE \\"OrderNumber\\"='O0001' AND \\"TenantId\\"=1") == 1 ]]
${backup?`capacity >/dev/null
production_snapshot >/dev/null
b=$backups/commerce-${backup}-storefront
trusted_dir "$b"
(cd "$b"; sha256sum --status --strict -c SHA256SUMS;pg_restore --file=/dev/null postgresql.dump;tar -tzf product-media.tar.gz >/dev/null;cmp -s commerce-api.env "$envfile")`:''}
f=$config/tester-credentials
[[ ! -L $f && $(stat -c %u:%a "$f") == 0:600 ]]
grep '^${key}=' "$f"`
  try{
    const result=execFileSync('ssh',['-n','-o','BatchMode=yes','-o','StrictHostKeyChecking=yes','-o','IdentitiesOnly=yes','-i',path.join(process.env.USERPROFILE,'.ssh','smartsofto_codex'),'root@178.128.235.178',
      "printf '%s' "+Buffer.from(script).toString('base64')+" | base64 -d | bash -c 'source /dev/stdin'"],{encoding:'utf8',timeout:45000,stdio:['ignore','pipe','ignore']}).trim()
    if(result.startsWith(key+'=')&&!result.includes('\n')&&result.length>key.length+1)return result.slice(key.length+1)
  }catch{}
  throw Error('QA identity, backup or private credential check failed')
}
module.exports={credential}
