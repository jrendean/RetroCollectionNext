// The public static build substitutes this entire module at build time.
export const preview:boolean=false

// Public board pages must never receive the catalog's headers or the user's session.
let nextBoardRead=0
export async function downloadBoard(slug:string){
  if(!/^[a-z0-9][a-z0-9_.,-]{0,145}$/.test(slug))throw Error('Choose a valid board reference.')
  if(Date.now()<nextBoardRead)throw Error('Wait six seconds between browser lookups.')
  nextBoardRead=Date.now()+6000
  const signal=AbortSignal.timeout(15000)
  try{
    const response=await fetch('https://theretroweb.com/motherboards/s/'+slug,{
      method:'GET',headers:{Accept:'text/html'},mode:'cors',credentials:'omit',
      referrerPolicy:'no-referrer',redirect:'error',cache:'no-store',signal
    })
    if(!response.ok)throw Error('Browser download · HTTP '+response.status+'. Open the reference to check access.')
    if(!response.body||!/^text\/html(?:;|$)/i.test(response.headers.get('content-type')??''))
      throw Error('Browser download · Expected an HTML board page.')
    const reader=response.body.getReader()
    const decoder=new TextDecoder()
    let total=0,html=''
    for(;;){
      const {done,value}=await reader.read()
      if(done)break
      total+=value.byteLength
      if(total>512*1024){
        await reader.cancel()
        throw Error('Browser download · The page exceeded the 512 KiB limit.')
      }
      html+=decoder.decode(value,{stream:true})
    }
    html+=decoder.decode()
    if(!html)throw Error('Browser download · The page was empty.')
    return html
  }catch(error){
    if(signal.aborted)throw Error('Browser download · The board site took longer than 15 seconds.')
    if(error instanceof TypeError)throw Error('Browser download · The page could not be shared with the catalog. Check your connection and paste the final page address if the link redirects.')
    throw error
  }
}

export function dispatch(path:string,options:RequestInit){
  return fetch('/api/'+path, {
    ...options, headers:{'X-Retro':'capture', ...options.headers}
  })
}
// Keep the catalog boundary for stored images. Local camera previews are object URLs.
export function thumbnail(src:string){
  return src.replace(/^\/api\/photos\//,'/api/thumbnails/')
}
