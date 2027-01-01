// Generate a tab-local preview. Re-encoding strips the original file name and EXIF.
// Photos share the browser's sessionStorage quota with the editable demo catalog.
export async function picture(file:File|string,edge=1000){
 const image=new Image()
 const src=typeof file==='string'?file:URL.createObjectURL(file)
 try{
   image.src=src
   await image.decode()
   const canvas=document.createElement('canvas')
   const scale=Math.min(1,edge/Math.max(image.naturalWidth,image.naturalHeight))
   canvas.width=Math.max(1,Math.round(image.naturalWidth*scale))
   canvas.height=Math.max(1,Math.round(image.naturalHeight*scale))
   const ctx=canvas.getContext('2d')!
   ctx.fillStyle='white'
   ctx.fillRect(0,0,canvas.width,canvas.height)
   ctx.drawImage(image,0,0,canvas.width,canvas.height)
   return canvas.toDataURL('image/jpeg',.78)+'#'+crypto.randomUUID()
 }catch{
   throw Error('Choose a photo this browser can display, such as JPEG or PNG.')
 }finally{if(typeof file!=='string')URL.revokeObjectURL(src)}
}
