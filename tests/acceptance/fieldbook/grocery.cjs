// Synthetic QA v1 data only. IDs below are fixture keys, never database IDs.
const version='fm45-v1'
const categories=['Milk & Dairy','Paneer & Cheese','Ghee & Butter','Sweets & Mithai','Traditional Foods','Everyday Essentials','Empty range (QA)','Inactive range (QA)']
  .map((name,i)=>({name,slug:version+'-'+(i+1),sortOrder:i+1,showOnHomepage:i<6,isActive:i!==7}))
const rows=[
 ['Full Cream Milk','500ml:35 1L:68','Pour over cereal or simmer for a pot of kheer.'],
 ['Toned Milk','500ml:29 1L:56','For everyday tea, coffee and breakfast bowls.'],
 ['Fresh Curd','200g:28 400g:52','Serve with parathas or whisk with cucumber and roasted cumin for raita.'],
 ['Sweet Lassi','200ml:30 500ml:69','A sweet yoghurt drink to serve chilled with lunch.'],
 ['Fresh Paneer','200g:90 500g:220 1kg:420','Cut into cubes for curries or crumble into a filling for stuffed flatbreads.'],
 ['Malai Paneer','200g:110 500g:260','A creamy paneer for tikka skewers and rich gravies.'],
 ['Cheese Cubes','100g:85 200g:165','Small cheese portions for snack plates and lunch boxes.'],
 ['Cheese Spread','180g:120','Spread on toast or layer in a vegetable sandwich.'],
 ['Cow Ghee','250ml:225 500ml:440 1L:850','Spoon over hot dal, finish a pulao or brush onto warm rotis.'],
 ['Desi Ghee','500ml:410 1L:790','For tempering spices, roasting flour and preparing traditional sweets.'],
 ['White Butter','100g:75 500g:350','Serve a spoonful with makki di roti or a hot aloo paratha.'],
 ['Salted Butter','100g:62 500g:295','For toast, grilled sandwiches and savoury baking.'],
 ['Gulab Jamun','250g:120 500g:230','Soft round sweets served in syrup, ideal for sharing after dinner.'],
 ['Rasgulla','500g:175 1kg:330','Light chenna balls in sugar syrup. Serve cool in small bowls.'],
 ['Milk Cake','250g:160 500g:310','A traditional milk sweet with a grainy texture and caramel notes.'],
 ['Mathura Peda','250g:145 500g:280','Small round milk sweets with a delicate sugar coating.'],
 ['Punjabi Mathri','200g:70 400g:135','A crisp savoury snack to pair with pickle and a cup of tea. Choose the smaller pack for a snack tray or share the larger pack at a family gathering. Serve alongside a bowl of curd or a selection of chutneys.'],
 ['Namak Para','200g:65 400g:120','Bite-sized savoury strips for snack bowls and tea breaks.'],
 ['Atta Pinni','250g:170 500g:325','A Punjabi wheat flour sweet rolled into round portions.'],
 ['Besan Ladoo','250g:135 500g:260','Round sweets with the nutty flavour of roasted gram flour.'],
 ['Honey','250g:145 500g:275','Drizzle over toast, spoon into curd or stir into a lemon dressing.'],
 ['Jaggery','500g:80 1kg:150','Break into pieces to serve with meals or grate into a winter dessert.'],
 ['Sugar','1kg:55 2kg:105','Granulated sugar for everyday drinks and baking.'],
 ['Rock Salt','100g:18 200g:34','For fruit chaat, chutneys and lemon drinks.']
]
const groups=rows.map(([displayName,packs,description],i)=>({
  displayName,description,category:Math.floor(i/4),featuredRank:([4,8,12,20].indexOf(i)+1)||null,
  packs:packs.split(' ').map((item,k)=>{
    const [size,price]=item.split(':')
    const packLabel=size.replace(/(\d)([a-zA-Z])/,'$1 $2')
    return {sku:'FM45-V1-'+(i+1)+'-'+(k+1),name:displayName+' '+packLabel,packLabel,
      price:Number(price),costPrice:0,type:3,unit:1,gstRate:[0,5,12][i%3],
      quantity:i===7||i===4&&k===2?0:i===2&&k===1?1:i===1&&k===0?2:36+k*12,
      isLooseQuantity:false,isOnlineApproved:true}
  })
}))
groups[23].packs.push({...groups[23].packs[0],name:'Inactive rock salt fixture with an intentionally long grocery catalogue display name',sku:'FM45-V1-HIDDEN',packLabel:'99 g',quantity:0,isOnlineApproved:false})
module.exports={version,categories,groups}
