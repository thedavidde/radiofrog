export function normalizeHotkey(value) {
 if(typeof value!=='string')return null;
 const raw=value.replace(/\s+/g,''),plus=raw.endsWith('+');
 const parts=(plus?raw.replace(/\++$/,''):raw).split('+');let key=plus?'+':parts.pop();
 if(!key)return null;const mods=new Set();
 for(const p of parts){if(!p)continue;const m=({ctrl:'Ctrl',control:'Ctrl',strg:'Ctrl',alt:'Alt',shift:'Shift',umschalt:'Shift',win:'Win',windows:'Win',meta:'Win',super:'Win'})[p.toLowerCase()];if(!m)return null;mods.add(m)}
 key=({space:'Space',spacebar:'Space',leertaste:'Space',return:'Enter',enter:'Enter',esc:'Escape',escape:'Escape',left:'ArrowLeft',right:'ArrowRight',up:'ArrowUp',down:'ArrowDown'})[key.toLowerCase()]||(key.length===1||/^f\d+$/i.test(key)?key.toUpperCase():key);
 return ['Ctrl','Alt','Shift','Win'].filter(m=>mods.has(m)).map(m=>m+'+').join('')+key;
}
export function hotkeyCommand(keys,combo){const target=normalizeHotkey(combo);return Object.entries(keys||{}).find(([key,value])=>value&&normalizeHotkey(key)===target)?.[1]}
