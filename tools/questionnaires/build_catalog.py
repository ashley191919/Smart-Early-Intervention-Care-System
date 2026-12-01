"""Transcribe supplied blank forms; no database access, publication or scoring.
Run with bundled Python: build_catalog.py --source-root <早療專題>.
"""
import argparse, hashlib, json, re, subprocess
from pathlib import Path
import openpyxl
from pypdf import PdfReader

parser = argparse.ArgumentParser()
parser.add_argument('--source-root', required=True)
args = parser.parse_args()
root = Path(args.source_root)
out = Path(__file__).resolve().parents[2] / 'EarlyInterventionCare.Api/wwwroot/forms'
out.mkdir(parents=True, exist_ok=True)
pdfroot = root / '早療智慧動態系統_1150922'
basic = next(pdfroot.glob('*基本資料*.pdf'))
sat = next(pdfroot.glob('*滿意度*.pdf'))
school = root / '自編學校行為問卷_FJUH_20260930.xlsx'

def form(code, title, role, source, version):
    return dict(schemaVersion='forms-v2', questionnaireCode=code, title=title,
                respondentRole=role, versionNumber=version, sourceReference=source.name,
                sourceSha256=hashlib.sha256(source.read_bytes()).hexdigest(),
                instructions='請依實際情況填寫；不適用或不清楚的選填欄位可以留空。', questions=[])

def add(f, section, label, typ='text', choices=None, required=False, **extra):
    q=dict(questionId=f['questionnaireCode']+'_'+str(len(f['questions'])+1).zfill(3),
           order=len(f['questions'])+1, section=section, text=label, type=typ,
           required=required, options=[])
    if choices: q['options']=[dict(value=str(i+1),label=v) for i,v in enumerate(choices)]
    if typ in ['text','textarea']: q['maxLength']=1000 if typ=='textarea' else 200
    if typ=='number': q.update(min=0,max=10000)
    q.update(extra); f['questions'].append(q); return q['questionId']

def text(f,s,label,**kw): return add(f,s,label,**kw)
def choice(f,s,label,values,**kw): return add(f,s,label,'singleChoice',values,**kw)
def multi(f,s,label,values,**kw): return add(f,s,label,'multiChoice',values,**kw)
def number(f,s,label,**kw): return add(f,s,label,'number',**kw)
def date(f,s,label,**kw): return add(f,s,label,'date',**kw)
def condition(qid,value): return dict(questionId=qid,value=value)

f=form('FJUH_INTAKE','輔仁大學附設醫院 早療評估個案基本資料','PARENT',basic,'source-undated-20261201')
s='基本資料'
text(f,s,'姓名',required=True);choice(f,s,'性別',['男','女']);text(f,s,'病歷號');date(f,s,'出生日期');date(f,s,'填寫日期',required=True)
s='一、個案轉介來源'
multi(f,s,'個案轉介來源',['早療通報轉介中心','家長','親友','醫療單位','社政單位','教育單位','其他']);text(f,s,'其他轉介來源')
s='二、自小養育狀況'
for i in range(1,4):
    for label in ['起始年齡（歲）','結束年齡（歲）','照顧者現年（歲）']: number(f,s,f'第 {i} 段養育：'+label)
    for label in ['照顧者','照顧者使用語言','照顧者教育程度']: text(f,s,f'第 {i} 段養育：'+label)
s='三、就學歷史'
choice(f,s,'是否曾就學',['無','有']);number(f,s,'預計幾歲上幼稚園');text(f,s,'預計就讀班級')
for i in range(1,3):
    number(f,s,f'第 {i} 段就學：起始年齡（歲）');number(f,s,f'第 {i} 段就學：結束年齡（歲）')
    text(f,s,f'第 {i} 段就學：幼稚園');text(f,s,f'第 {i} 段就學：班級');choice(f,s,f'第 {i} 段就學：時段',['全日','半日'])
s='四、家長主要在意問題'
concerns={
'1. 語言':['說話慢，表達差','發音不清楚','答非所問，不會對答','口吃','流口水','吃東西嗆咳'],
'2. 動作':['大動作發展慢','動作不靈活、平衡問題（如常跌倒）','手部動作發展慢','動作慢吞吞（如跑步偏慢）','走路姿勢異常','局部肢體問題（如扁平足）'],
'3. 學習':['學習慢','學習動機低落','不喜歡上學'],
'4. 人際':['不太理熟悉的人','怕陌生人','與人少眼神接觸','不易和同儕建立關係','易和同儕起衝突','不守團體規則','手足關係問題','師生關係問題','學校管教問題'],
'5. 情緒':['情緒起伏大','易恐懼','易焦慮','易怒','愛哭','急躁'],
'6. 活動與注意力':['活動量高，好動','注意力不集中，易分心'],
'7. 感官知覺':['聽力問題','視力問題（斜視／弱視／遠視／近視）','視覺動作問題','觸覺（缺乏反映／過度排斥），如：排斥被觸碰'],
'8. 生活作息':['大小便問題','睡眠問題','飲食問題'],
'9. 行為':['自傷行為（撞頭、摳／咬手）','攻擊行為（推／打／咬人）','怪異言行'],
'10. 認知理解':['不懂常見指令','對複雜句子或多重訊息沒反應','有聽沒有懂'],
'11. 其他':['重覆的行為／動作／活動','對特定玩具／物品有強烈喜好','挫折忍受度低','喜歡盯著特定東西看','有困難與照顧者分離','抓下體','常亂拿別人東西','頻轉圈或來回跑','頻尿或尿床']}
for label,values in concerns.items(): multi(f,s,label,values)
text(f,s,'怪異言行，請詳述',typ='textarea');text(f,s,'12. 除了上述之外',typ='textarea')
s='五、就診目的';multi(f,s,'就診目的',['確定目前能力','確定診斷病因','申請手冊','入學前鑑定','學校建議'])
s='六、家庭狀況'
choice(f,s,'父母婚姻狀況',['結婚同居','結婚分居','未婚同居','未婚分居','離婚']);number(f,s,'離婚（年）')
for label in ['兄人數','姐人數','弟人數','妹人數','排行']: number(f,s,label)
for who in ['父親','母親']:
    text(f,s,who+'姓名');date(f,s,who+'生日');choice(f,s,who+'教育程度',['小學','中學','高中','專科','大學','碩士','博士','其他']);text(f,s,who+'其他教育程度')
    choice(f,s,who+'是否有職業',['無','有']);text(f,s,who+'職業別');text(f,s,who+'職位');choice(f,s,who+'國籍',['本國籍','外國籍']);text(f,s,who+'外國籍國名')
choice(f,s,'目前居住家庭型態',['小家庭','大家庭','單親','寄養家庭','其他']);text(f,s,'其他家庭型態')
s='七、療育情況'
number(f,s,'來本院交通時間（分鐘）');status=choice(f,s,'療育現況',['未曾接受療育（後續題目免填）','曾療育但中斷','持續療育中'])
therapy_start=len(f['questions'])
multi(f,s,'曾接受過的療育項目',['職能治療','物理治療','語言治療','機構早療課程','其他']);text(f,s,'其他療育項目')
multi(f,s,'療育地點',['醫院：輔大附醫','醫院：其他','復健科診所：輔大診所','復健科診所：其他','其他：機構日托','其他：居家療育','其他'])
text(f,s,'其他醫院（請列舉）');text(f,s,'其他復健科診所（請列舉）');text(f,s,'其他療育地點')
for label in ['職能治療','物理治療','語言治療','其他治療']: number(f,s,label+'目前療育頻率（次／週）')
text(f,s,'其他治療名稱')
for q in f['questions'][therapy_start:]: q['enableWhen']=dict(questionId=status,values=['2','3'])
s='八、發展及疾病史'
choice(f,s,'家族史',['無','有']);text(f,s,'家族史：與孩童關係')
multi(f,s,'家族疾病史',['智能障礙','自閉症','過動症','構音異常','口吃','聽障：先天','聽障：後天','精神疾病：思覺失調症','精神疾病：躁鬱症','精神疾病：憂鬱症','精神疾病：焦慮症','染色體異常：唐氏症','染色體異常：脆弱染色體 X','染色體異常：其他']);text(f,s,'其他染色體異常')
choice(f,s,'母親懷孕：受孕方式',['自然受孕','人工受孕','試管嬰兒']);choice(f,s,'母親懷孕：營養狀況',['佳','可','不佳','很差']);choice(f,s,'母親懷孕：精神狀況',['佳','可','不佳','很差']);choice(f,s,'計畫生產',['預期懷孕','意外懷孕'])
number(f,s,'孕次');number(f,s,'生次');multi(f,s,'流產情況',['自然流產','人工流產','治療性流產'])
choice(f,s,'出生週期',['足月產','不足月產']);number(f,s,'懷孕週數（週）');number(f,s,'出生體重（g）');choice(f,s,'生產方式',['自然產','剖腹產']);text(f,s,'剖腹產原因')
multi(f,s,'生產異常',['胎兒窘迫症','生產時窒息','真空吸引／產鉗','胎兒急救','出生時臍帶繞頸'])
for label in ['母親孕期用藥狀況','母親物質濫用狀況']:
    choice(f,s,label,['無','有']);text(f,s,label+'說明')
choice(f,s,'新生兒篩檢',['未做','有做：正常','有做：異常']);text(f,s,'新生兒篩檢異常說明')
multi(f,s,'生理異常：新生兒及幼兒期（無則略過）',['顱內出血','呼吸暫停','吸允不佳','插鼻胃管','保溫箱','曾手術','抽筋','感染','黃疸','換血'])
multi(f,s,'生理異常：疾病史（無則略過）',['癲癇','先天腦部疾病','腦部外傷','心臟疾病','其他重大疾病'])
for label in ['頭部控制','翻身','坐','走','叫爸爸媽媽','伸手抓物','疊字（如：抱抱）','爬行','單詞（如：不要）','句子']: number(f,s,'發展史：'+label+'（個月）')
number(f,s,'目前身高（公分）');number(f,s,'目前體重（公斤）')
care={
'吃':['自己會拿奶瓶喝奶或拿餅乾吃','會用聲音或動作表達想吃東西或想喝水','自己用湯匙吃東西','可使用吸管喝飲料','自己可以雙手拿著杯子喝水','自己用筷子夾食物吃','吃喝東西很常會掉落殘渣','吃飯耗時過長，無法在一定時間內進食完畢'],
'穿脫衣物':['可自己脫掉外套或鞋子（不包含開扣子與解鞋帶）','可自己穿上襪子、鞋子（可能對不正、穿錯腳，不含繫鞋帶）','可以自己脫褲子','可以自己穿褲子','可以自己穿上衣','可自己脫套頭的衣服','可以扣一般大小的扣子','可以自己拉拉鍊','可完全獨立穿脫衣物'],
'盥洗':['別人幫忙洗澡時，會配合抬手或抬腳','洗手時，可雙手互相搓洗','能獨立完成洗手及擦乾','可自行刷牙','在少許協助或監督下，可自己洗臉、洗澡及擦乾'],
'如廁':['尿布濕了或髒了時，會有不舒服的表現','可主動表達要尿尿','白天可規律如廁，僅偶爾尿濕褲子或大便在褲子','可自行完成所有如廁的步驟包括穿脫褲子、擦拭、沖水及洗手'],
'生活作息及參與':['規律作息','管理自己的事物','主動協助家庭事務']}
for label,values in care.items():
    multi(f,s,'生活自理發展：'+label,values);text(f,s,label+'需協助部份',typ='textarea')
s='九、除了兒童的問題，您其他的困擾'
multi(f,s,'其他困擾',['經濟問題','夫妻問題','公婆媳婿／與長輩間的衝突','身心困擾（如：失眠，焦慮，憂鬱）','工作問題','其他']);text(f,s,'其他困擾說明',typ='textarea')

g=form('FJUH_SATISFACTION','輔大醫院早期療育兒童家長對早期療育服務滿意度調查表','PARENT',sat,'20220831')
g['instructions']='親愛的家長您好：這份問卷主要想了解您對早期療育服務的滿意度。請依實際情況填寫；未於本院接受療育者，療育滿意度部分免填。'
s='壹、兒童基本資料';date(g,s,'填寫日期',required=True);choice(g,s,'您與小朋友的關係',['父','母','祖父母','外籍雇傭','其他']);text(g,s,'其他關係');choice(g,s,'小朋友性別',['男','女']);date(g,s,'小朋友出生日期');date(g,s,'評估日期')
for label in ['醫院間數','復健診所間數']: choice(g,s,'早期療育資源使用：'+label,['一間','兩間','三間','四間','五間以上'])
multi(g,s,'就學與療育資源',['一般幼稚園普通班','早療機構','發展中心','特殊學校婦幼'])
for label in ['物理治療','職能治療','語言治療','臨床心理','其他治療']:
    choice(g,s,label+'項目及頻率',['不需要','<1 次／週','1–2 次／週','3 次／週','4 次／週','4 次以上／週'])
text(g,s,'其他治療名稱');multi(g,s,'小朋友平常的主要照顧者（可複選）',['父親','母親','祖父母','保母','親戚'])
# Preserve all 7+14 source statements, removing only PDF line wrapping.
sattext='\n'.join(p.extract_text() for p in PdfReader(sat).pages)
part=sattext.split('一、聯合評估服務滿意度',1)[1]
segments=part.split('二、療育滿意度',1)
ratings=['非常滿意','滿意','普通','不滿意','非常不滿意']
for section,content in [('貳、一、聯合評估服務滿意度',segments[0]),('貳、二、療育滿意度',segments[1])]:
    gate=None
    if '二、療育' in section: gate=choice(g,section,'是否於本院接受療育',['於本院接受療育（繼續填寫）','未於本院接受療育（以下免填）'],required=True)
    matches=re.findall(r'(\d+)\.\s*(.*?)\s+5\s+4\s+3\s+2\s+1',content,re.S)
    assert len(matches)==(14 if gate else 7),len(matches)
    for n,label in matches:
        qid=choice(g,section,re.sub(r'\s+','',label),ratings,required=True)
        q=g['questions'][-1]
        for i,o in enumerate(q['options']): o['value']=str(5-i)
        if gate:q['enableWhen']=condition(gate,'1')

h=form('FJUH_SCHOOL','自編學校行為問卷','TEACHER',school,'20260930')
w=openpyxl.load_workbook(school,data_only=True);ws=w.worksheets[0]
h['instructions']=ws['A1'].value
for section,start,end,comment in [('範疇一',3,23,24),('範疇二',26,45,46),('範疇三',48,66,67)]:
    for row in range(start,end+1):
        assert isinstance(ws.cell(row,1).value,int)
        choice(h,section,str(ws.cell(row,2).value).strip(),['總是（100%，9次以上）','經常（75%，7–8次）','有時（50%，4–6次）','很少（25%，1–3次）','從不（0%，0次）'],required=True)
        h['questions'][-1]['sourceCell']=f'{ws.title}!B{row}'
    text(h,section,section+'：其他意見或觀察（補充）',typ='textarea')
assert len([q for q in h['questions'] if q['type']=='singleChoice'])==60
# Reuse the existing scale wording and options without editing the original workbench.
repo=Path(__file__).resolve().parents[2]
legacy_file=repo/'EarlyInterventionCare.Api/wwwroot/js/teacher-workspace.js'
legacy=json.loads(subprocess.check_output(['node','-e',"const fs=require('fs'),vm=require('vm');const s=fs.readFileSync(process.argv[1],'utf8');const a=s.indexOf('let forms=')+10,b=s.indexOf('\\n];',a)+2;process.stdout.write(JSON.stringify(vm.runInNewContext(s.slice(a,b))));",str(legacy_file)],encoding='utf-8'))
existing=[]
for old in legacy:
    item=form('SNAP_IV' if old['id']=='snap' else 'CLANCY',old['title'],'PARENT',legacy_file,'existing-source-v1')
    item['sourceReference']=old['source'];item['instructions']=old['instructions']
    for i,label in enumerate(old['questions']):
        choice(item,old['title'],label,old['options'],required=True)
        for n,o in enumerate(item['questions'][-1]['options']):o['value']=str(n)
    existing.append(item)
forms=existing+[f,g,h]
for data in forms:
    (out/(data['questionnaireCode'].lower()+'.json')).write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
(out/'catalog.json').write_text(json.dumps([dict(code=x['questionnaireCode'],title=x['title'],role=x['respondentRole'],file=x['questionnaireCode'].lower()+'.json',version=x['versionNumber'],questionCount=len(x['questions'])) for x in forms],ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print([(x['questionnaireCode'],len(x['questions'])) for x in forms])
