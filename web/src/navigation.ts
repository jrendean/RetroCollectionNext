import {createContext,useContext,useLayoutEffect,type RefObject} from 'react'

export type DraftState={dirty:boolean;saving:boolean}
export const DraftContext=createContext<RefObject<DraftState>|null>(null)

// Only the mounted editor owns a draft. The header checks before mutating navigation state.
export function useDraft(dirty:boolean,saving:boolean){
 const state=useContext(DraftContext)
 useLayoutEffect(()=>{
   if(state)state.current={dirty,saving}
   function warn(event:BeforeUnloadEvent){
     event.preventDefault()
     event.returnValue=true
   }
   if(dirty)window.addEventListener('beforeunload',warn)
   return ()=>{
     if(state)state.current={dirty:false,saving:false}
     window.removeEventListener('beforeunload',warn)
   }
 },[state,dirty,saving])
}

export function canLeave(draft:DraftState){
 return !draft.saving&&(!draft.dirty||window.confirm('Discard unsaved changes? Your edits and any unsaved photos will be lost.'))
}
