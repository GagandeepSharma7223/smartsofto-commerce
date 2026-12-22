// Synthetic public API responses. Never seed these into a hosted catalogue.
const categories = ['Meadow','Orchard','Seasonal collection with an exceptionally long display name'].map((name,i)=>({
  name,id:i+1,slug:['meadow','orchard','seasonal'][i],showOnHomepage:i!==2,sortOrder:i,primaryImageUrl:null
}))
const storage = 'Fictional storage notes. '.repeat(40)+'End of sample.'
const products = [
  ['Alpha pack',40,4,1,'100 g',1], ['Alpha pack',75,2,1,'200 g',1], ['Alpha pack',99,0,1,'300 g',1],
  ['Alpha reserve',55,2,1], ['Beta sample',20,5,2], ['Delta sample',32,0,2],
  ['Cedar special edition with a particularly long fictional product display name',66,1,2],
  ['Hidden sample',15,2,1]
].map(([name,price,quantity,categoryId,packLabel='50 g',group],i)=>({
  id:101+i,name,price,quantity,categoryId,packLabel,storefrontProductGroupId:group,
  categorySlug:categories[categoryId-1].slug,categoryName:categories[categoryId-1].name,
  description:i===6?'Sample description. '.repeat(24):'Fictional selection '+(101+i),
  currency:'INR',gstRate:i%2?undefined:0,isActive:i!==7,featuredRank:[2,2,2,3,1][i],
  primaryImageUrl:i===4?null:'/media/logo.png',storageInstructions:i===0?storage:null,
  images:i===0?['/media/logo.png','/media/placeholder.svg'].map((url,index)=>({id:index+1,url,sortOrder:index,isPrimary:!index})):[]
}))
const published = products.filter(p=>p.isActive)
const routes = { '/api/Products':published, '/api/storefront/categories':categories }
for(const p of published) routes['/api/Products/'+p.id]=p
async function quotes(p) {
  await p.context().route('http://127.0.0.1:47832/api/Orders/price',r=>{
    const items=r.request().postDataJSON().items.map(({productId,quantity})=>{
      const unitPrice=published.find(x=>x.id===productId)?.price
      return {productId,quantity,unitPrice,lineTotal:quantity*unitPrice}
    })
    const subtotal=items.reduce((a,b)=>a+b.lineTotal,0)
    return r.fulfill({json:{items,total:subtotal,subtotal}})
  })
}
module.exports={routes,published,products,quotes}
