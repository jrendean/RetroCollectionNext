import {dispatch} from './transport'

export type Shot = { file: File; preview: string }
export const limit = 8

export function validate(files: File[], savedCount=0) {
  if (savedCount+files.length > limit) return 'Use up to eight photos per item.'
  if (files.some(f => !f.size || f.size > 20*1024*1024)) return 'Use photos up to 20 MB each.'
  if (files.reduce((sum, f) => sum+f.size, 0) > 100*1024*1024) return 'Keep the photos under 100 MB.'
  if (files.some(f => !/^image\/(jpeg|png|heic|heif|webp|avif)$/i.test(f.type) &&
    !/\.(jpe?g|png|heic|heif|webp|avif)$/i.test(f.name))) return 'Choose JPEG, HEIC, PNG, WebP or AVIF photos.'
}

export async function request(path: string, options: RequestInit = {}) {
  const response=await dispatch(path,options)
  if (response.status === 401) throw new Error('Your sign-in expired. Reload the page to sign in again.')
  if(!response.ok&&path==='boards/lookup'){
    // Only display the API's safe diagnosis. A reverse proxy may supply an HTML error page.
    const detail=response.headers.get('content-type')?.includes('application/json')?await response.json().catch(()=>null):null
    const status=detail?.upstream?' · HTTP '+detail.upstream:''
    const hops=detail?.hops?' · '+detail.hops+' redirect'+(detail.hops===1?'':'s'):''
    if(detail?.stage&&detail.message&&detail.source)
      throw new Error('The Retro Web · '+detail.stage+status+hops+'\n'+detail.message+'\n'+detail.source)
    throw new Error('Board lookup · App HTTP '+response.status+'. Check the board reference and try again.')
  }
  if (response.status === 429) throw new Error('Too many attempts. Try again in a minute.')
  if (response.status===413 && path==='import') throw new Error('Choose a backup up to 16 GiB.')
  if (response.status === 413) throw new Error('Choose fewer photos and try again.')
  if (!response.ok) throw new Error([400,409].includes(response.status) ? await response.text() : 'The PC could not complete that request. Try again.')
  return response
}
export {thumbnail} from './transport'
export function displayPhoto(src:string){
  return src.startsWith('/')&&/\.hei[cf]$/i.test(src)?src+'?view=jpeg':src
}
