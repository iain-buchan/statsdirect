using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using System.Text.Json;
using SpreadsheetGear;

internal static partial class Program
{
    // Isolated, in-memory feasibility test. No workbook is written to disk.
    static void CheckEmbeddedModel()
    {
        var sample=Path.Combine(fixtures,"Coaching study.xlsx");
        var model=Path.Combine(fixtures,"exchange","mac-return.json");
        var set=Factory.GetWorkbookSet(CultureInfo.InvariantCulture);
        var graph=File.ReadAllText(model);
        var original=File.ReadAllBytes(sample);
        var first=set.Workbooks.OpenFromStream(new MemoryStream(original));
        string key="_StatsDirect_Test_";
        var links=JsonDocument.Parse(graph).RootElement.GetProperty("nodes").EnumerateArray().Select(n=>n.GetProperty("link")).ToArray();
        foreach(var l in links) {
          string c=l.GetProperty("column").GetString();
          first.Names.Add(key+c,"=Study!$"+c+"$1").Visible=false;
        }
        const string location="customXml/item1.xml";
        const string rels="xl/_rels/workbook.xml.rels";
        XNamespace ns="http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace sd="urn:statsdirect.example:models:test";
        const string kind="http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXml";
        void Assert(bool ok,string test){
            if(!ok)throw new Exception("Failure in "+test);
            Console.WriteLine("PASS "+test);
        }
        void put(ZipArchive z,string name,XDocument doc){
            z.GetEntry(name)?.Delete();
            using var w=z.CreateEntry(name).Open(); doc.Save(w);
        }
        XDocument get(ZipArchive z,string name){using var s=z.GetEntry(name).Open();return XDocument.Load(s);}
        byte[] save(IWorkbook book,bool embed){
            using var output=new MemoryStream();
            book.SaveToStream(output,FileFormat.OpenXMLWorkbook);
            if(embed){
               using var zip=new ZipArchive(output,ZipArchiveMode.Update,true);
               var linksDoc=get(zip,rels);
               if(!linksDoc.Root.Elements().Any(e=>(string)e.Attribute("Id")=="rIdTestDiagram")){
                 linksDoc.Root.Add(new XElement(ns+"Relationship",new XAttribute("Id","rIdTestDiagram"),new XAttribute("Type",kind),new XAttribute("Target","../"+location)));
                 put(zip,rels,linksDoc);
               }
               put(zip,location,new XDocument(new XElement(sd+"model",graph)));
            }
            return output.ToArray();
        }
        bool embedded(byte[] bytes){
            using var z=new ZipArchive(new MemoryStream(bytes),ZipArchiveMode.Read);
            return z.GetEntry(location)!=null&&get(z,location).Root.Value==graph&&get(z,rels).Root.Elements().Any(e=>(string)e.Attribute("Type")==kind);
        }
        var one=save(first,true);first.Close();Assert(embedded(one),"custom XML contains the complete Mac-edited diagram");
        var second=set.Workbooks.OpenFromStream(new MemoryStream(one));
        void checklinks(IWorkbook book,string expectedSheet,int offset){
           foreach(var l in links){
             var c=l.GetProperty("column").GetString();var n=book.Names[key+c];var cell=n.RefersToRange;
             if(n.Visible||cell.Worksheet.Name!=expectedSheet||cell.Row!=0||cell.Column!=c[0]-65+offset||!Equals(cell.Value,l.GetProperty("heading").GetString()))throw new Exception("link failed: "+c);
           }
           Console.WriteLine("PASS all five hidden workbook names identify their headings with original Practice now at "+book.Names[key+"C"].RefersTo);
        }
        checklinks(second,"Study",0);
        Console.WriteLine("Ordinary save retains original diagram part and relationship: "+embedded(save(second,false)));
        var ws=second.Worksheets[0];ws.Name="Study renamed";ws.Cells["A1"].EntireColumn.Insert(InsertShiftDirection.Right);
        var two=save(second,true);second.Close();
        Assert(embedded(two),"explicit part write survives second save");
        var third=set.Workbooks.OpenFromStream(new MemoryStream(two));
        checklinks(third,"Study renamed",1);
        third.Worksheets[0].Cells["D1"].Value="Practice revised";
        Assert(Equals(third.Names[key+"C"].RefersToRange.Value,"Practice revised"),"heading rename retains the same named reference");
        third.Worksheets[0].Cells["D1"].EntireColumn.Delete(DeleteShiftDirection.Left);
        Console.WriteLine("Deleted Practice column: "+third.Names[key+"C"]?.RefersTo+"; new column at D1: "+third.Worksheets[0].Cells["D1"].Value);
        Assert(third.Names[key+"C"]==null||third.Names[key+"C"].RefersTo.Contains("#REF!"),"deleting a column breaks its link instead of retargeting it");
        var three=save(third,true);third.Close();
        var fourth=set.Workbooks.OpenFromStream(new MemoryStream(three));
        Console.WriteLine("After save/reload, deleted link: "+fourth.Names[key+"C"]?.RefersTo+"; next node: "+fourth.Names[key+"D"]?.RefersTo);
        Assert(fourth.Names[key+"C"]==null||fourth.Names[key+"C"].RefersTo.Contains("#REF!"),"deleted link still broken after resave");
        fourth.Close();
        Assert(File.ReadAllBytes(sample).SequenceEqual(original),"original workbook stayed unchanged");
    }
}
