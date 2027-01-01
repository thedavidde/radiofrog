"""Validated, local-only language packs shared with the Windows application."""
import json,os,pathlib,re,tempfile
BASE=pathlib.Path(__file__).resolve().parent
CONFIG=pathlib.Path(os.environ.get('XDG_CONFIG_HOME',pathlib.Path.home()/'.config'))/'Radiolist'
CUSTOM=CONFIG/'translations/custom.json'
MAX_BYTES=2*1024*1024
STRINGS={};LANGUAGE='de';ERROR=''
def _unique(pairs):
    result={}
    for key,value in pairs:
        if key in result:raise ValueError('Duplicate language key: '+key)
        result[key]=value
    return result

def read_pack(path,known=None):
    path=pathlib.Path(path)
    if path.stat().st_size>MAX_BYTES:raise ValueError('Language file larger than 2 MiB.')
    data=json.loads(path.read_text(encoding='utf-8-sig'),object_pairs_hook=_unique)
    if not isinstance(data,dict) or data.get('formatVersion')!=1 or not isinstance(data.get('strings'),dict):raise ValueError('Invalid language file format.')
    name=data.get('name');base=data.get('baseLanguage','de')
    if not isinstance(name,str) or not name.strip() or len(name)>80 or any(ord(c)<32 for c in name) or base not in ('de','en'):raise ValueError('Invalid language name or base language.')
    if len(data['strings'])>10000:raise ValueError('Too many language entries.')
    for key,value in data['strings'].items():
        if not isinstance(value,str) or not value.strip() or len(value)>20000 or '\0' in value:raise ValueError('Invalid translation value: '+key)
        if known is not None and key not in known:raise ValueError('Unknown translation key: '+key)
        def slots(s):return sorted(re.findall(r'(?<!\{)\{([0-9]+)(?:,-?[0-9]+)?(?::[^{}]*)?\}',s.replace('{{','').replace('}}','')))
        if slots(key)!=slots(value):raise ValueError('Missing or changed placeholders: '+key)
        # .NET formatting is parsed by the engine as well before a pack is selected.
    return data

def english():
    path=BASE/'languages/en.json'
    if not path.exists():path=BASE.parent/'translations/en.json'
    return read_pack(path)['strings']

def initialise():
    global STRINGS,LANGUAGE,ERROR
    try:
        path=CONFIG/'settings.json'
        language=json.loads(path.read_text()).get('Language','de') if path.exists() else ('en' if next((v for v in (os.environ.get(n,'') for n in ('LC_ALL','LC_MESSAGES','LANG')) if v and v not in ('C','POSIX') and not v.startswith('C.')),'').startswith('en') else 'de')
        if language=='en':STRINGS=english();LANGUAGE='en'
        elif language=='custom':
            pack=read_pack(CUSTOM,english());STRINGS=dict(english()) if pack.get('baseLanguage')=='en' else {};STRINGS.update(pack['strings']);LANGUAGE='custom'
    except (OSError,ValueError,TypeError,RecursionError) as ex:STRINGS={};LANGUAGE='de';ERROR='Sprachdatei konnte nicht geladen werden: '+str(ex)

def T(source):return STRINGS.get(source,source)
def import_pack(path):
    pack=read_pack(path,english());CUSTOM.parent.mkdir(parents=True,exist_ok=True)
    fd,tmp=tempfile.mkstemp(prefix='.language-',dir=CUSTOM.parent)
    try:
        with os.fdopen(fd,'w',encoding='utf-8') as file:json.dump(pack,file,ensure_ascii=False,indent=2)
        os.replace(tmp,CUSTOM)
    finally:
        if os.path.exists(tmp):os.unlink(tmp)

def export_template(path):
    target=pathlib.Path(path)
    pack={'formatVersion':1,'language':'custom','name':'My translation','baseLanguage':'en','strings':english()}
    fd,tmp=tempfile.mkstemp(prefix='.radiofrog-language-',dir=target.parent)
    try:
        with os.fdopen(fd,'w',encoding='utf-8') as file:json.dump(pack,file,ensure_ascii=False,indent=2)
        os.replace(tmp,target)
    finally:
        if os.path.exists(tmp):os.unlink(tmp)

initialise()
