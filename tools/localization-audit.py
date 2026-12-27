#!/usr/bin/env python3
"""Conservative localization review inventory; candidates are not a translation percentage.
Usage: python priscru-full-audit.py /path/to/PriscRu --json output.json
No repository files modified. Reads only source/resx and asset-generator source.
"""
import argparse, collections, json, pathlib, re, sys, xml.etree.ElementTree as ET
p=argparse.ArgumentParser();p.add_argument('repo',type=pathlib.Path);p.add_argument('--json',type=pathlib.Path);p.add_argument('--strict-resources',action='store_true');a=p.parse_args()
root=a.repo.resolve()
CSSTR=r'(?<![A-Za-z0-9_])(?:\$@|@\$|\$|@)?"(?:\\.|[^"\\])*"'
RUSTSTR=r'(?<![A-Za-z0-9_])(?:[bcr])?"(?:\\.|[^"\\])*"'
# XML literal attributes actually rendered; exclude design-time d:, markup-extension bindings,
# name/key/test IDs, input gestures, enum/command/URI formats. Single-word labels count.
XML_ATTR=re.compile(r'(?<![\w:])(?:Text|Content|Title|Header|Watermark|Description|PathTip|Caption|Label|Tip|ToolTip\.Tip|AutomationProperties\.Name|PlaceholderText|Message|Prompt|AcceptButtonText|CancelButtonText|PrimaryButtonText|SecondaryButtonText)\s*=\s*"([^"\n]+)"')
CS_UI=re.compile(r'\b(?:Text|Content|Title|Header|Watermark|Description|Caption|Tooltip|ToolTip|Label|Message|Prompt|DisplayName|Name|SubjectName|TextHint)\s*(?:=|=>)|\b(?:ShowNotice(?:Async)?|ShowConfirm(?:Async)?|ShowSelectFilesDialog|ShowSaveFileDialog|ShowError|ShowMessage|ShowToast|SetToolTip|ShowDialog|TextBlock|MenuItem|Button|Dialog|Notify|Loc\.Translate|Description|DisplayName|Category|SettingsGroup|ModeOption)\b')
RUST_UI=re.compile(r'\b(?:label|button|heading|checkbox|radio|text|hint|tooltip|on_hover_text|title|message|description|caption|show_error|MessageBoxW?|show_notice|notice|toast|window_title|RichText::new|Label::new|Button::new)\b\s*(?:[:=(]|$)|\b(?:Prompt|Hint|Tip|ToolTip|Action|ButtonLabel|ModeLabel)\b')
VISUAL_DEMO=re.compile(r'\b(?:text|WORD|TEXT[0-9]*|LABEL|draw\.text|d\.text|text_overlay)\b\s*(?:=|\()')
IGNORE=re.compile(r'^(?:[\w.]+(?:\.xaml|\.axaml|\.png|\.jpg|\.gif|\.svg|\.exe|\.dll|\.json|\.zip|\.css|\.cs|\.rs|\.xml|\.ico|\.ttf|\.mp4)|(?:https?|file|res|avares)://|[\w]+(?:[._:/-][\w]+)+|[#@][\w\d]+|\w+\(.*\)|[\d.\-+%#* ]+)$')
KEY_OR_PROTO=re.compile(r'^(?:[A-Za-z_]+_[A-Za-z0-9_]+|[A-Za-z]+(?:[A-Z][a-z]+)+|(?:Ctrl|Shift|Alt|Cmd|Win|Super)\+.*)$')
FORMATS=re.compile(r'^(?:\{.*\}|[A-Z\d+./ -]{1,14})$')
RU=re.compile(r'[А-Яа-яЁё]');LATIN=re.compile(r'[A-Za-z]{2,}')
def candidate(s):
 s=s.strip()
 if not LATIN.search(s) or RU.search(s) or not s:return False
 if s.startswith(('{Binding','{TemplateBinding','{DynamicResource','{StaticResource','{loc:','{CompiledBinding','{x:','{OnPlatform','{OnFormFactor','{x:Static')):return False
 if IGNORE.fullmatch(s) or KEY_OR_PROTO.fullmatch(s) or FORMATS.fullmatch(s):return False
 return True

def area(path):
 s=path.as_posix()
 if s.startswith('ui/Prisc.Ui/VideoEditor') or s.startswith('ui/Prisc.Video') or s.startswith('tools/track-tips'):return 'video'
 if s.startswith('ui/Prisc.Ui/Editor') or s.startswith('ui/Prisc.Drawing') or s.startswith('tools/tool-tips'):return 'editor'
 if s.startswith('ui/Prisc.Upload'):return 'upload'
 if s.startswith('crates/prisc_capture'):return 'capture_native'
 if s.startswith('crates/'):return 'other_native'
 if s.startswith('ui/Prisc.Ui/App.axaml.cs') or s.startswith('ui/Prisc.Ipc'):return 'app_ipc'
 return 'managed_other'

def add(path,line,kind,s):
 if candidate(s):findings.append({'area':area(path),'path':path.as_posix(),'line':line,'kind':kind,'text':s})

def key_values(path):
 return {x.attrib['name']:x.findtext('value') or '' for x in ET.parse(path).getroot().findall('data')} if path.exists() else {}
shared_keys=key_values(root/'ui/Prisc.Shared/Localization/Strings.resx')
shared_ru=key_values(root/'ui/Prisc.Shared/Localization/Strings.ru.resx')
shared_values=set(shared_keys.values()); static_key_errors=[]
findings=[]; source_files=0
for folder in ('ui','crates','tools/tool-tips','tools/track-tips'):
 for f in (root/folder).rglob('*'):
  if f.suffix not in ('.axaml','.cs','.rs','.py') or not f.is_file():continue
  rel=f.relative_to(root)
  if any(x in ('obj','bin','target','obs-studio','tests','examples','testdata','TestData') or x.endswith(('.Tests','.Benchmarks')) for x in rel.parts) or f.name.endswith(('.g.cs','.designer.cs')):continue
  source_files+=1
  txt=f.read_text(encoding='utf-8-sig',errors='replace')
  # Strip comment-only lines; line number preserved. This isn't a full parser; manual review required.
  for n,line in enumerate(txt.splitlines(),1):
   t=line.lstrip()
   if t.startswith(('//','/*','*','<!--','# ')) or t.startswith('///'):continue
   if f.suffix=='.axaml':
    for m in XML_ATTR.finditer(line):add(rel,n,'xaml_display_attribute',m[1])
    for m in re.finditer(r'\{loc:T\s+([A-Za-z0-9_]+)\}',line):
     if m[1] not in shared_keys or m[1] not in shared_ru:static_key_errors.append({'path':rel.as_posix(),'line':n,'key':m[1],'kind':'xaml_loc_key_missing'})
    continue
   if f.suffix=='.py':
    if VISUAL_DEMO.search(line) and not t.startswith(('"""',"'''")):
     for m in re.finditer(CSSTR,line):add(rel,n,'rendered_demo_candidate',m[0].strip('"'))
    continue
   if f.suffix=='.cs':
    for m in re.finditer(r'Loc\.T\(\s*"([A-Za-z0-9_]+)"',line):
     if m[1] not in shared_keys or m[1] not in shared_ru:static_key_errors.append({'path':rel.as_posix(),'line':n,'key':m[1],'kind':'managed_loc_key_missing'})
    for m in re.finditer(r'Loc\.Translate\(\s*"([^"\n]+)"',line):
     if m[1] not in shared_values:add(rel,n,'loc_translate_fallback_review',m[1])
   # Primary language literals only. Include line if UI consumer or likely UI error path.
   pat=CSSTR if f.suffix=='.cs' else RUSTSTR
   for m in re.finditer(pat,line):
    s=m[0][m[0].find('"')+1:-1]
    before=line[:m.start()]
    if re.search(r'(?:Loc\.(?:T|F|Translate)|UploadText\.T|[A-Za-z]+Text\.(?:T|F))\s*\($',before):continue
    if f.suffix=='.cs' and CS_UI.search(line):add(rel,n,'cs_ui_sink_candidate',s)
    elif f.suffix=='.rs' and RUST_UI.search(line):add(rel,n,'rust_ui_sink_candidate',s)
    elif re.search(r'\b(?:throw new \w*Exception|return Err|anyhow!|bail!)\s*\(',line):add(rel,n,'error_path_review',s)

resource_errors=[]; resource_inventory=[]
for neutral_path in sorted(root.glob('ui/**/*.resx')):
 if '.' in neutral_path.stem or any(x in ('bin','obj') for x in neutral_path.parts):continue
 ru_path=neutral_path.with_name(neutral_path.stem+'.ru.resx')
 def data(f):
  if not f.exists():return {}
  items=ET.parse(f).getroot().findall('data');keys=[x.attrib['name'] for x in items if x.find('value') is not None]; d={x.attrib['name']:x.findtext('value') or '' for x in items if x.find('value') is not None}
  if len(keys)!=len(set(keys)):resource_errors.append({'path':str(f.relative_to(root)),'kind':'duplicate_resource_key'})
  return d
 en=data(neutral_path);ru=data(ru_path)
 missing=sorted(en.keys()-ru.keys());extra=sorted(ru.keys()-en.keys());bad=sorted(k for k in en.keys()&ru.keys() if sorted(re.findall(r'(?<!\{)\{\d+(?=[,:}])',en[k]))!=sorted(re.findall(r'(?<!\{)\{\d+(?=[,:}])',ru[k])))
 empty=sorted(k for k,v in ru.items() if not v.strip() and en.get(k,'').strip());same=sorted(k for k in en.keys()&ru.keys() if en[k]==ru[k] and LATIN.search(en[k]));
 row={'path':str(neutral_path.relative_to(root)),'neutral_keys':len(en),'russian_keys':len(ru),'missing_keys':missing,'extra_keys':extra,'placeholder_mismatches':bad,'empty_translations':empty,'identical_english_review':same};resource_inventory.append(row)
 if missing or extra or bad or empty:resource_errors.append(row)
# Deduplicate same path/line/text only, leave separate occurrences for reviewers.
findings=list({(f['path'],f['line'],f['kind'],f['text']):f for f in findings}.values());findings.sort(key=lambda f:(f['area'],f['path'],f['line'],f['kind'],f['text']))
report={'scope':str(root),'source_files':source_files,'candidates_by_area':dict(collections.Counter(f['area'] for f in findings)),'candidates_by_kind':dict(collections.Counter(f['kind'] for f in findings)),'resource_sets':resource_inventory,'resource_errors':resource_errors,'missing_static_loc_keys':static_key_errors,'candidates':findings,'limitations':'Heuristic source-review inventory only. Multiline expressions, data-driven enum names, external OS/SDK text, images/GIF content, runtime-generated labels, fonts and accessibility require manual/runtime checks; source candidate counts are not localization completion percentages.'}
if a.json:a.json.write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
print(json.dumps({k:v for k,v in report.items() if k not in ('candidates','resource_sets','resource_errors')},ensure_ascii=False,indent=2))
for r in resource_inventory:print(f"{r['path']}: {r['neutral_keys']} neutral / {r['russian_keys']} RU; missing {len(r['missing_keys'])}, extra {len(r['extra_keys'])}, placeholders {len(r['placeholder_mismatches'])}, empty {len(r['empty_translations'])}, identical English items to review {len(r['identical_english_review'])}")
if (resource_errors or static_key_errors) and a.strict_resources:sys.exit(1)
