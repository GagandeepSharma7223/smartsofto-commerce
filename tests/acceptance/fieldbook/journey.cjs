// Step, not module, determines the order. Dynamic/private records open at their real parent.
const steps = [
 ['Homepage','Understand the offer','/','Review trust, hero, imagery and perceived shifts'],
 ['Navigation and footer','Find help and return home','/','Check touch targets, menu focus and shortcuts'],
 ['Categories','Discover a range','/#categories','Check actual category publication and ordering'],
 ['Shop','Compare available products','/products','Verify live product range and merchandising'],
 ['Search and sort','Narrow the selection','/products','Check physical phone keyboard and Back behaviour'],
 ['Product and variants','Choose a pack from Shop','/products','Compare labels with approved specifications and Admin'],
 ['Public information','Identify the operator and policies','/about','Review wording, support channels and legal obligations'],
 ['Add to cart','Choose items and quantities','/products','Verify touch selection and live stock'],
 ['Cart','Change the basket','/cart','Verify authoritative prices, availability and mobile rotation'],
 ['Registration and sign-in','Access an account','/login'],
 ['Profile and sessions','Review account details','/profile'],
 ['Delivery addresses','Manage destinations','/profile'],
 ['Delivery eligibility','Check PIN and charges','/checkout'],
 ['Checkout, pricing and GST','Review totals','/checkout'],
 ['Payment recovery','Resolve a payment attempt','/checkout'],
 ['Order confirmation','Review a completed purchase via order history','/orders'],
 ['My Orders','Find purchases','/orders'],
 ['Order tracking','Select an order and track delivery','/orders'],
 ['Invoice and receipt','Inspect documents for a selected order','/orders'],
 ['Cancellation','Review eligibility on an order','/orders'],
 ['Refund tracking','Check outstanding amounts','/orders'],
 ['Delivery exceptions','Review failed delivery and next steps','/orders'],
 ['Replacement','Follow a support resolution','/account-support'],
 ['Customer support','Get help','/contact'],
 ['Repeat purchase','Find previous items and shop again','/orders','No dedicated reorder route. Confirm scope manually.'],
 ['Staff access','Enter the dashboard','/login'],
 ['Category management','Organize the shop','/products/storefront-categories'],
 ['Products and variants','Maintain products','/products'],
 ['Inventory','Review stock and lots','/inventory'],
 ['Pricing and taxation','Verify product configuration','/products'],
 ['Delivery zones','Inspect serviceability','/delivery-settings'],
 ['Acceptance and packing','Prepare orders','/orders'],
 ['Dispatch and delivery','Track handover','/orders'],
 ['Cancellations and refunds','Review exceptions','/orders'],
 ['Customer support desk','Manage customer requests','/support'],
 ['Reporting','Reconcile activity','/analytics'],
 ['Business settings and permissions','Check access and operational gates','/']
]
const primary = [0,1,10,12,5,6,9,13,14,14,15,18,26,28,29,32,22,20,21,23,24,18,36,2,37,32,37]
function links(c){
  if(c.pages)return c.pages
  const n=Number(c.id.slice(-3)),g=c.g
  if(g===1)return [[1],[1,2],[2,7],[2,4],[2,6],[1,2],[2,3],[2,17],[2,10],[7,24],[1,6],[6],[9],[6],[1]][n-1]
  if(g===2)return [1,3,18].includes(n)?[10,11,17]:[10,11]
  if(g===3)return [4,5,6].includes(n)?[11]:[11,12]
  if(g===4)return [3,11,12,16,18].includes(n)?[3,4,5]:[13,14,15,19].includes(n)?[4,6]:[5,4]
  if(g===6)return [1,4,5,6,25].includes(n)?[8,9]:n===21?[9,10]:[9]
  if(g===11)return [n===1?16:n===2||n>=15?19:n<=6?17:18,18]
  if(g===23)return [[14],[2],[4],[4],[6],[2],[4],[9],[12],[13],[19],[5],[24],[4],[4],[14],[5],[2],[9],[18],[2],[9],[32],[32],[6]][n-1]
  if(g===24)return [[14],[11],[37],[11],[19],[29],[10],[14],[12],[12],[12],[29],[15],[4],[12],[19],[6],[14],[37],[10],[9],[28],[37],[37],[37]][n-1]
  const pages=[primary[g]]
  const rules=[[11,/customer session/i],[12,/saved address/i],[13,/delivery charge|eligibility/i],
    [15,/payment recovery/i],[19,/invoice|receipt/i],[21,/refund/i],[22,/reschedul|failed delivery/i],
    [24,/complaint|support/i],[25,/reorder|repeat purchase/i],[27,/categor/i],[30,/GST|tax rate|price/i],[31,/zone/i],
    [33,/dispatch|handover|delivered|handoff|booking/i],[35,/staff response|assign|lead|private note/i],[37,/permission|role/i]]
  if([17,18].includes(g))pages.push(34)
  if([15,16,18,21,25].includes(g)&&/cancel/i.test(c.title))pages.push(20,34)
  for(const [page,re] of rules)if(re.test(c.title))pages.push(page)
  if(g===5&&n===5)pages.push(8)
  if(g===20&&[1,3,4,5,6,16,17,20].includes(n))pages.push(7)
  return pages
}
module.exports=cases=>steps.map(([name,goal,path,review],i)=>{
  const step=i+1
  return {step,name,goal,review,url:(step>25?'https://qa-admin.freshmooz.com':'https://qa.freshmooz.com')+path,
    ids:cases.filter(c=>links(c)?.includes(step)).map(c=>c.id)}
})
