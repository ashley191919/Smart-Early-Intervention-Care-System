using System.Text.Json;
using EarlyInterventionCare.Api.DTOs.Questionnaires;
using EarlyInterventionCare.Api.Services.Questionnaires;
var pass=0;
void Check(bool ok,string label){if(!ok)throw new Exception(label);pass++;}
void Reject(Action action){try{action();throw new Exception("Expected invalid answer");}catch(QuestionnaireWorkflowException e){Check(e.Code=="INVALID_ANSWERS","invalid answers fail closed");}}
var validator=new QuestionnaireAnswerValidator();var today=DateOnly.FromDateTime(DateTime.Today);
var documents=Directory.GetFiles("EarlyInterventionCare.Api/wwwroot/forms","*.json").Where(x=>!x.EndsWith("catalog.json")).ToDictionary(x=>Path.GetFileNameWithoutExtension(x),File.ReadAllText);
foreach(var (code,json) in documents)
{
 using var doc=JsonDocument.Parse(json);var root=doc.RootElement;var questions=root.GetProperty("questions").EnumerateArray().ToArray();
 Check(questions.Select(q=>q.GetProperty("questionId").GetString()).Distinct().Count()==questions.Length,"stable unique fields");
 var answers=questions.Where(q=>q.GetProperty("required").GetBoolean()&&!q.TryGetProperty("enableWhen",out _)).Select(q=>
  new QuestionnaireAnswer(q.GetProperty("questionId").GetString(),q.GetProperty("type").GetString() switch{"singleChoice"=>q.GetProperty("options")[0].GetProperty("value").GetString(),"date"=>today.ToString("yyyy-MM-dd"),_=>"合成填答"})).ToArray();
 if(code=="fjuh_satisfaction")answers=answers.Select(a=>a.QuestionId==questions.First(q=>q.TryGetProperty("text",out var t)&&t.GetString()=="是否於本院接受療育").GetProperty("questionId").GetString()?a with{OptionValue="2"}:a).ToArray();
 QuestionnaireSubmission Input(QuestionnaireAnswer?[] values)=>new(Guid.NewGuid(),"合成填表人",today.ToString("yyyy-MM-dd"),values,null);
 var valid=validator.Validate(json,Input(answers),today,true);Check(valid.Answers.Length==answers.Length,"all required active fields accepted");
 validator.Validate(json,Input([]),today,false);Check(true,"partial draft allowed");
 Reject(()=>validator.Validate(json,Input(answers.Skip(1).ToArray()),today,true));
 Reject(()=>validator.Validate(json,Input(answers.Concat([new QuestionnaireAnswer("FOREIGN","1")]).ToArray()),today,true));
 Reject(()=>validator.Validate(json,Input(answers.Concat([answers[0]]).ToArray()),today,true));
 foreach(var q in questions.Where(q=>!q.TryGetProperty("enableWhen",out _)).GroupBy(q=>q.GetProperty("type").GetString()).Select(g=>g.First()))
 {
  var id=q.GetProperty("questionId").GetString();var type=q.GetProperty("type").GetString();
  var value=type switch{"singleChoice"=>"FORGED","multiChoice"=>"[\"FORGED\"]","number"=>"-5","date"=>"2026-02-30",_=>new string('x',1001)};
  Reject(()=>validator.Validate(json,Input([new(id,value)]),today,false));
 }
 if(code=="fjuh_satisfaction")
 {
  var gate=questions.First(q=>q.TryGetProperty("text",out var t)&&t.GetString()=="是否於本院接受療育").GetProperty("questionId").GetString();
  var enabled=answers.Select(a=>a.QuestionId==gate?a with{OptionValue="1"}:a).ToArray();
  Reject(()=>validator.Validate(json,Input(enabled),today,true));
  var hidden=questions.First(q=>q.TryGetProperty("enableWhen",out _));
  Reject(()=>validator.Validate(json,Input(answers.Concat([new QuestionnaireAnswer(hidden.GetProperty("questionId").GetString(),"5")]).ToArray()),today,true));
 }
 if(code=="fjuh_school")Check(questions.Count(q=>q.GetProperty("type").GetString()=="singleChoice")==60&&questions.Count(q=>q.GetProperty("type").GetString()=="textarea")==3,"60 original school statements and three comments");
}
Console.WriteLine($"RESULT: {pass} PASS, 0 FAIL; structured definitions and server validation, no database or external mail.");
