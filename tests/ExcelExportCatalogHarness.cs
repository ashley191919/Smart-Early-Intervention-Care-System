using System.Text.Json;
using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using EarlyInterventionCare.Api.Services.Exports;

var checks=0;
void Check(bool ok,string name){checks++;if(!ok)throw new Exception(name);}
var directory=Path.Combine("tests","fixtures","forms-v2-1628974");
var output=args.Length>0?args[0]:Path.Combine(Path.GetTempPath(),"medical-excel-catalog");Directory.CreateDirectory(output);
foreach(var file in new[]{"snap_iv","clancy","fjuh_intake","fjuh_satisfaction","fjuh_school"})
foreach(var omissions in new[]{false,true})
{
 var source=ExportFixture.Create(); var definition=File.ReadAllText(Path.Combine(directory,file+".json"));
 using var json=JsonDocument.Parse(definition);var root=json.RootElement;var questions=root.GetProperty("questions").EnumerateArray().ToArray();
 source.Version.DefinitionSnapshot=definition;source.Version.RespondentRole=root.GetProperty("respondentRole").GetString()!;
 source.Task.RespondentRole=source.Version.RespondentRole;source.Version.VersionNumber=root.GetProperty("versionNumber").GetString()!;
 source.Questionnaire.QuestionnaireCode=root.GetProperty("questionnaireCode").GetString()!;
 var answers=new Dictionary<string,string>();
 var controls=questions.Where(q=>q.TryGetProperty("enableWhen",out _)).Select(q=>q.GetProperty("enableWhen"))
   .GroupBy(w=>w.GetProperty("questionId").GetString()!).ToDictionary(g=>g.Key,g=>g.First());
 foreach(var q in questions){var id=q.GetProperty("questionId").GetString()!;var enabled=true;
  if(q.TryGetProperty("enableWhen",out var w))enabled=answers.TryGetValue(w.GetProperty("questionId").GetString()!,out var previous)&&
   (w.TryGetProperty("values",out var vs)?vs.EnumerateArray().Any(x=>x.GetString()==previous):w.GetProperty("value").GetString()==previous);
  if(!enabled||omissions&&!q.GetProperty("required").GetBoolean())continue;
  var type=q.GetProperty("type").GetString();
  var value=type switch{
   "singleChoice"=>controls.TryGetValue(id,out var condition)&&!omissions?(condition.TryGetProperty("values",out var values)?values[0].GetString()!:condition.GetProperty("value").GetString()!):q.GetProperty("options")[0].GetProperty("value").GetString()!,
   "multiChoice"=>JsonSerializer.Serialize(q.GetProperty("options").EnumerateArray().Take(2).Reverse().Select(o=>o.GetProperty("value").GetString()).ToArray()),
   "date"=>"2026-12-06", "number"=>q.GetProperty("min").GetDecimal().ToString(System.Globalization.CultureInfo.InvariantCulture),
   "textarea"=>"=原始合成文字\r\n第二行",_=>"合成文字"};answers.Add(id,value);
 }
 source.Response!.AnswersJson=JsonSerializer.Serialize(answers.Select(x=>new{questionId=x.Key,optionValue=x.Value}));
 var original=JsonSerializer.Serialize(source);var doc=ExportFixture.Map(source);Check(JsonSerializer.Serialize(source)==original,"source immutable");
 Check(doc.Questions.Count==questions.Length,"no omitted questions");
 Check(doc.Questions.Select(q=>q.QuestionId).SequenceEqual(questions.Select(q=>q.GetProperty("questionId").GetString())),"order preserved");
 var result=new ExcelExportService().Export(doc);var path=Path.Combine(output,file+(omissions?"-omitted":"")+".xlsx");File.WriteAllBytes(path,result.Content);
 using(var package=SpreadsheetDocument.Open(path,false))Check(!new OpenXmlValidator().Validate(package).Any(),"valid OpenXML "+file);
 using(var book=new XLWorkbook(path)){var sheet=book.Worksheet(1);var cols=sheet.PageSetup.PrintAreas.Single().RangeAddress.LastAddress.ColumnNumber;
  Check(!sheet.Protection.IsProtected,"editable sheet");Check(!sheet.CellsUsed().Any(c=>c.HasFormula),"literal text only");
  foreach(var q in doc.Questions){var cell=sheet.Column(cols+1).CellsUsed().Single(c=>c.GetString()==q.QuestionId);var row=cell.Address.RowNumber;
   Check(sheet.Cell(row,cols+2).GetString()==q.AnswerCode,"unaltered raw value "+q.QuestionId);
   Check(sheet.Cell(row,2).GetString()==q.Text,"question matches trace "+q.QuestionId);
   if(q.Type is "singleChoice" or "multiChoice" && q.AnswerState=="ANSWERED"){
    var selected=q.SelectedCodes!.Count;var next=sheet.Column(cols+1).CellsUsed().Where(c=>c.Address.RowNumber>row).Select(c=>c.Address.RowNumber).DefaultIfEmpty(sheet.LastRowUsed()!.RowNumber()+1).Min();
    Check(sheet.Range(row,1,next-1,cols).CellsUsed().Count(c=>c.GetString()=="☑")==selected,"selected marks "+q.QuestionId);
   }
  }
  foreach(var section in doc.Sections)Check(sheet.Column(1).CellsUsed().Any(c=>c.GetString()==section.Title),"section exists");
  sheet.Cell("A1").Value="合成編輯驗證";book.SaveAs(Path.Combine(output,file+(omissions?"-omitted":"")+"-editable.xlsx"));
 }
 using(var edited=new XLWorkbook(Path.Combine(output,file+(omissions?"-omitted":"")+"-editable.xlsx")))Check(edited.Worksheet(1).Cell("A1").GetString()=="合成編輯驗證","saved edit roundtrip");
 Console.WriteLine($"PASS {file} {source.Task.RespondentRole} {source.Version.VersionNumber} {questions.Length} questions omissions={omissions}");
}
Console.WriteLine($"Excel catalog PASS {checks} checks; synthetic answers, exact 1628974 snapshots; artifacts {output}");
