import {createContext,useContext,useLayoutEffect,useRef,useState,type RefObject} from 'react'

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

export type Screen='loading'|'home'|'inventory'|'add'|'archive'|'models'|'model-edit'|'detail'|'edit'|'photos'|'build'|'choices'
export type BrowseFilters={noPhoto:boolean;specs:Record<string,string>;type:string;status:string;keyword:string;ownership:string}
export const emptyFilters:BrowseFilters={noPhoto:false,specs:{},type:'',status:'',keyword:'',ownership:'All'}
export type BrowseProps={filters:BrowseFilters;changeFilters:(changes:Partial<BrowseFilters>)=>void}

type Page={
 screen:Screen;id?:string;group:string;term:string;index:number;filters:BrowseFilters
}
type Visit={page:Page;top:number;rails:number[]}
const rails=()=>Array.from(document.querySelectorAll<HTMLElement>('.rail'))
const capture=(page:Page):Visit=>({page,top:window.scrollY,rails:rails().map(el=>el.scrollLeft)})

// Only an opaque session marker and position go into browser history. Searches,
// filters and item identifiers live in this tab until the app unmounts.
export function useCatalogHistory(page:Page,leave:()=>boolean,restore:(page:Page,message:string)=>void){
 const [session]=useState(()=>crypto.randomUUID())
 const visits=useRef<Visit[]>([])
 const cursor=useRef(0)
 const pending=useRef<Visit|undefined>(undefined)
 const returning=useRef<{message:string;photo?:number}|undefined>(undefined)
 useLayoutEffect(()=>{
   const original=history.scrollRestoration
   history.scrollRestoration='manual'
   history.replaceState({session,position:0},'')
   return ()=>{history.scrollRestoration=original}
 },[session])

 useLayoutEffect(()=>{
   if(pending.current){
     const {top,rails:offsets}=pending.current
     pending.current=undefined
     rails().forEach((el,i)=>el.scrollLeft=offsets[i]??0)
     window.scrollTo({top,behavior:'instant'})
   }
   function pop(event:PopStateEvent){
     const target=event.state?.position
     const here=cursor.current
     if(event.state?.session!==session||!Number.isInteger(target)||target===here)return
     const visit=visits.current[target]
     if(!visit)return
     if(returning.current===undefined&&!leave()){
       // The browser has already moved. Bounce back without unmounting the draft.
       history.go(here-target)
       return
     }
     visits.current[here]=capture(page)
     cursor.current=target
     pending.current=visit
     restore({...visit.page,index:returning.current?.photo??visit.page.index},returning.current?.message??'')
     returning.current=undefined
   }
   window.addEventListener('popstate',pop)
   return ()=>window.removeEventListener('popstate',pop)
 })

 function push(){
   const position=cursor.current+1
   visits.current.length=position
   visits.current[position-1]=capture(page)
   history.pushState({session,position},'')
   cursor.current=position
 }
 function back(message='',photo?:number){
   returning.current={message,photo}
   history.back()
 }
 return {push,back,previous:visits.current[cursor.current-1]?.page}
}
