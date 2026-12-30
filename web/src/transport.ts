// The public static build substitutes this entire module at build time.
export const preview:boolean=false

export function dispatch(path:string,options:RequestInit){
  return fetch('/api/'+path, {
    ...options, headers:{'X-Retro':'capture', ...options.headers}
  })
}
