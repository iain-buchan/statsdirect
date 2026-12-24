using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using StatsDirect.UI;

// How diagrams are stored in an .xlsx package: the custom XML part, its relationship and what is refused.
internal static class PackageChecks
{
    internal static int Run(string fixtures)
    {
        const string part = "customXml/statsdirect-graphical-models.xml";
        const string rels = "xl/_rels/workbook.xml.rels";
        const string types = "[Content_Types].xml";
        const string relation = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXml";
        const string unrelated = "customXml/item1.xml";
        const string xmlNamespace = "urn:statsdirect:graphical-models:1";
        const string otherXml = "<other>retain this unrelated XML</other>";
        const int max = 4 * 1024 * 1024;
        var original = File.ReadAllBytes(Path.Combine(fixtures, "Coaching study.xlsx"));
        var diagram = File.ReadAllText(Path.Combine(fixtures, "exchange", "mac-return.json"));
        var example = JsonSerializer.Serialize(new {
            format="StatsDirect-Workbook-DAG", version=1, active="0123456789abcdef0123456789abcdef",
            models=new[] {new {id="0123456789abcdef0123456789abcdef", diagram=JsonDocument.Parse(diagram).RootElement,
                anchors=new Dictionary<string,string>{{"C","_SDGM_0123456789abcdef0123456789abcdef"}}}}
        });
        var checks = 0;
        void Check(bool condition, string name)
        {
            if (!condition) throw new Exception(name);
            checks++;
            Console.WriteLine("PASS " + name);
        }
        void Reject(Action action, string name)
        {
            try { action(); }
            catch (InvalidDataException) { Check(true, name); return; }
            throw new Exception("Accepted invalid " + name);
        }
        MemoryStream Copy(byte[] b)
        {
            var s = new MemoryStream();
            s.Write(b);
            return s;
        }
        void Update(MemoryStream stream, Action<ZipArchive> edit)
        {
            stream.Position=0;
            using var zip=new ZipArchive(stream,ZipArchiveMode.Update,true);
            edit(zip);
        }
        byte[] Bytes(ZipArchive zip, string name)
        {
            using var source=zip.GetEntry(name).Open();
            using var copy=new MemoryStream();
            source.CopyTo(copy);
            return copy.ToArray();
        }
        string Text(ZipArchive zip, string name) => Encoding.UTF8.GetString(Bytes(zip,name));
        void Put(ZipArchive zip,string name,string text,bool append=false)
        {
            if (!append) zip.GetEntry(name)?.Delete();
            using var target=zip.CreateEntry(name).Open();
            target.Write(Encoding.UTF8.GetBytes(text));
        }
        void Edit(ZipArchive zip,string name,Action<XElement> transform)
        {
            var xml=XElement.Parse(Text(zip,name));
            transform(xml);
            Put(zip,name,xml.ToString(SaveOptions.DisableFormatting));
        }
        XElement ModelRel(XElement root) => root.Elements().Single(e=>(string)e.Attribute("Target")=="../"+part);
        string Wrap(string text) => "<models xmlns=\""+xmlNamespace+"\">"+text+"</models>";
        byte[] ReadBytes(MemoryStream stream,string name)
        {
            using var zip=new ZipArchive(stream,ZipArchiveMode.Read,true);
            return Bytes(zip,name);
        }

        using var book=Copy(original);
        Check(GraphicalPackage.Read(book)==null&&book.Position==0&&book.CanWrite,"sample has no embedded diagram, stream stays open and rewound");
        var sheet=ReadBytes(book,"xl/worksheets/sheet1.xml");
        var workbookXml=ReadBytes(book,"xl/workbook.xml");
        Update(book,z=>{
            Put(z,unrelated,otherXml);
            Put(z,"unrelated/[Content_Types].xml",otherXml);
            Put(z,"unrelated/customXml/statsdirect-graphical-models.xml",otherXml);
            Edit(z,rels,r=>r.Add(new XElement(r.Name.Namespace+"Relationship",new XAttribute("Id","rIdStatsDirectModels"),
                new XAttribute("Type",relation),new XAttribute("Target","../"+unrelated))));
        });
        Check(GraphicalPackage.Read(book)==null,"ordinary unrelated custom XML does not load a model");
        book.Position=book.Length;
        GraphicalPackage.Write(book,example);
        Check(book.CanRead&&book.Position==0,"stream remains open and rewound after writing");
        var valid=book.ToArray();
        using(var ro=new MemoryStream(valid,false)) Check(GraphicalPackage.Read(ro)==example&&ro.CanRead&&ro.Position==0,"read-only XLSX reopens with the exact Mac-edited diagram");
        using(var zip=new ZipArchive(book,ZipArchiveMode.Read,true))
        {
            var model=XElement.Parse(Text(zip,part));
            Check(model.Name==XName.Get("models",xmlNamespace)&&model.Value==Convert.ToBase64String(Encoding.UTF8.GetBytes(example)),"canonical XML root and unwrapped base64");
            var link=ModelRel(XElement.Parse(Text(zip,rels)));
            Check((string)link.Attribute("Type")==relation&&(string)link.Attribute("Id")!="rIdStatsDirectModels","workbook relationship has a unique ID and standard custom XML type");
        }
        var changed="{\"title\":\"Étude → β 🔬\",\"models\":[{},{}]}";
        GraphicalPackage.Write(book,changed);
        Check(GraphicalPackage.Read(book)==changed,"updating preserves literal Unicode without duplicate parts or relationships");
        GraphicalPackage.Write(book,null);
        Check(GraphicalPackage.Read(book)==null,"removing the last model clears the relationship and part");
        GraphicalPackage.Write(book,null);
        Check(Encoding.UTF8.GetString(ReadBytes(book,unrelated))==otherXml&&Encoding.UTF8.GetString(ReadBytes(book,rels)).Contains("../"+unrelated),"repeated removal preserves unrelated XML and link");
        Check(Encoding.UTF8.GetString(ReadBytes(book,"unrelated/[Content_Types].xml"))==otherXml &&
            Encoding.UTF8.GetString(ReadBytes(book,"unrelated/customXml/statsdirect-graphical-models.xml"))==otherXml,"similar part names at unrelated locations are preserved");
        Check(ReadBytes(book,"xl/worksheets/sheet1.xml").SequenceEqual(sheet)&&ReadBytes(book,"xl/workbook.xml").SequenceEqual(workbookXml),"worksheet and workbook payloads unchanged");

        using(var noDefaults=Copy(original))
        {
            Update(noDefaults,z=>Edit(z,types,r=>r.Elements().Single(e=>(string)e.Attribute("Extension")=="xml").Remove()));
            GraphicalPackage.Write(noDefaults,example);
            Check(GraphicalPackage.Read(noDefaults)==example&&Encoding.UTF8.GetString(ReadBytes(noDefaults,types)).Contains("/"+part),"declares an XML content type when the manifest has no XML default");
            GraphicalPackage.Write(noDefaults,null);
            Check(!Encoding.UTF8.GetString(ReadBytes(noDefaults,types)).Contains("/"+part),"removal cleans up the part-specific content type");
        }
        using(var absolute=Copy(valid))
        {
            Update(absolute,z=>Edit(z,rels,r=>ModelRel(r).SetAttributeValue("Target","/"+part)));
            Check(GraphicalPackage.Read(absolute)==example,"absolute package target accepted");
        }
        void Bad(string label,Action<ZipArchive> corrupt)
        {
            using var copy=Copy(valid);
            Update(copy,corrupt);
            Reject(()=>GraphicalPackage.Read(copy),label);
            if (!copy.CanRead||copy.Position!=0) throw new Exception("Broken stream after "+label);
        }
        Bad("orphan part",z=>Edit(z,rels,r=>ModelRel(r).Remove()));
        Bad("missing part",z=>z.GetEntry(part).Delete());
        Bad("duplicate part",z=>Put(z,part,Wrap("e30="),true));
        Bad("case alias for part",z=>Put(z,part.ToLowerInvariant(),Wrap("e30="),true));
        Bad("traversal path",z=>Put(z,"../"+part,Wrap("e30="),true));
        Bad("embedded traversal segment",z=>Put(z,part.Replace("customXml/","customXml/spare/../"),Wrap("e30="),true));
        Bad("encoded path alias",z=>Put(z,part.Replace("/","/%2e/"),Wrap("e30="),true));
        Bad("alternate relationship document path",z=>Put(z,rels.Replace("/","\\"),Text(z,rels),true));
        Bad("duplicate relationship document",z=>Put(z,rels,Text(z,rels),true));
        Bad("duplicate manifest",z=>Put(z,types,Text(z,types),true));
        Bad("duplicate relationship",z=>Edit(z,rels,r=>{var copy=new XElement(ModelRel(r));copy.SetAttributeValue("Id","newId");r.Add(copy);}));
        Bad("second relationship with query alias",z=>Edit(z,rels,r=>{var copy=new XElement(ModelRel(r));copy.SetAttributeValue("Id","newId");copy.SetAttributeValue("Target","../"+part+"?copy");r.Add(copy);}));
        Bad("duplicate relationship ID",z=>Edit(z,rels,r=>ModelRel(r).SetAttributeValue("Id","rId1")));
        Bad("external relationship",z=>Edit(z,rels,r=>ModelRel(r).SetAttributeValue("TargetMode","External")));
        Bad("unsafe relative relationship",z=>Edit(z,rels,r=>ModelRel(r).SetAttributeValue("Target","../../"+part)));
        Bad("wrong relationship type",z=>Edit(z,rels,r=>ModelRel(r).SetAttributeValue("Type","invalid")));
        Bad("wrong relationship root",z=>Put(z,rels,"<R/>"));
        Bad("wrong content type root",z=>Put(z,types,"<T/>"));
        Bad("wrong content type",z=>Edit(z,types,r=>r.Elements().Single(e=>(string)e.Attribute("Extension")=="xml").SetAttributeValue("ContentType","text/plain")));
        Bad("wrong model namespace",z=>Put(z,part,"<models>e30=</models>"));
        Bad("multiple XML roots",z=>Put(z,part,Wrap("e30=")+Wrap("e30=")));
        Bad("DTD prohibited",z=>Put(z,part,"<!DOCTYPE models [<!ENTITY a 'e30='>]>"+Wrap("&a;")));
        Bad("nested child element",z=>Put(z,part,Wrap("<x/>")));
        Bad("bad base64",z=>Put(z,part,Wrap("#")));
        Bad("bad UTF-8",z=>Put(z,part,Wrap(Convert.ToBase64String(new byte[]{123,34,97,34,58,34,255,34,125}))));
        Bad("malformed JSON",z=>Put(z,part,Wrap(Convert.ToBase64String(Encoding.UTF8.GetBytes("{")))));
        Bad("JSON array instead of object",z=>Put(z,part,Wrap("W10=")));
        Bad("oversized XML part",z=>Put(z,part,Wrap(new string('a',6*1024*1024))));
        Bad("oversized decoded payload",z=>Put(z,part,Wrap(Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"a\":\""+new string('a',max-7)+"\"}")))));
        var exact="{\"a\":\""+new string('x',max-8)+"\"}";
        GraphicalPackage.Write(book,exact);
        Check(GraphicalPackage.Read(book)==exact,"exact 4 MiB limit accepted");
        var before=book.ToArray();
        Reject(()=>GraphicalPackage.Write(book,exact+" "),"oversized write");
        Reject(()=>GraphicalPackage.Write(book,"{\"a\":\""+new string('é',max/2)+"\"}"),"UTF-8 bytes counted before write");
        Reject(()=>GraphicalPackage.Write(book,"{\"a\":1,\"a\":2}"),"duplicate JSON property rejected");
        Reject(()=>GraphicalPackage.Write(book,"[]"),"non-object write");
        Reject(()=>GraphicalPackage.Write(book,"{\"a\":\"\ud800\"}"),"unpaired surrogate rejected");
        Check(book.ToArray().SequenceEqual(before),"invalid input rejected before modifying the staged stream");
        Check(original.SequenceEqual(File.ReadAllBytes(Path.Combine(fixtures, "Coaching study.xlsx"))),"sample workbook unchanged");

        // Use the actual Excel output, when available, in addition to deterministic
        // package simulations that can run without Excel or a desktop session.
        foreach(var edit in new[]{"ordinary","structural"})
        {
            var path=Path.Combine(fixtures,"excel",edit+".xlsx");
            using var seed=File.OpenRead(Path.Combine(fixtures,"books","two-models","Coaching study.xlsx"));
            using var saved=File.OpenRead(path);
            var expected=GraphicalPackage.Read(seed);
            Check(expected!=null&&GraphicalPackage.Read(saved)==expected&&saved.Position==0,
                "Excel "+edit+" save preserves both diagram definitions and all anchor identifiers");
        }

        // Excel assigns part numbers independently of diagram identity. Simulate a
        // second custom XML item while preserving the unrelated first one.
        const string numbered="customXml/item2.xml";
        XElement NumberedRel(XElement root) => root.Elements().Single(e=>(string)e.Attribute("Target")=="../"+numbered);
        using var excel=Copy(valid);
        Update(excel,z=>{
            Put(z,numbered,Text(z,part));
            z.GetEntry(part).Delete();
            Edit(z,rels,r=>ModelRel(r).SetAttributeValue("Target","../"+numbered));
        });
        var renamed=excel.ToArray();
        Check(GraphicalPackage.Read(excel)==example,"find model in second numbered part after unrelated custom XML");
        using(var absolute=Copy(renamed))
        {
            Update(absolute,z=>{
                Edit(z,rels,r=>NumberedRel(r).SetAttributeValue("Target","/"+numbered));
                Edit(z,types,r=>{
                    r.Elements().Single(e=>(string)e.Attribute("Extension")=="xml").Remove();
                    r.Add(new XElement(r.Name.Namespace+"Override",new XAttribute("PartName","/"+numbered),
                        new XAttribute("ContentType","application/xml")));
                });
            });
            Check(GraphicalPackage.Read(absolute)==example,"absolute numbered package target with explicit content type");
        }
        using(var foreign=Copy(renamed))
        {
            Update(foreign,z=>Put(z,numbered,"<models xmlns=\"urn:third-party\">irrelevant</models>"));
            Check(GraphicalPackage.Read(foreign)==null,"numbered model with unrelated namespace ignored");
        }
        void VerifyEditedPackage(int expectedCount)
        {
            using var z=new ZipArchive(excel,ZipArchiveMode.Read,true);
            var links=XElement.Parse(Text(z,rels)).Elements().Where(e=>(string)e.Attribute("Type")==relation)
                .Select(e=>((string)e.Attribute("Target")).TrimStart('.','/')).ToArray();
            Check(links.Count(n=>n==unrelated)==1&&Text(z,unrelated)==otherXml,"unrelated XML and workbook relationship preserved");
            var parts=z.Entries.Where(e=>e.FullName==part||e.FullName==numbered).Select(e=>e.FullName).ToArray();
            Check(parts.Length==expectedCount&&links.Length==expectedCount+1&&parts.All(links.Contains),
                "exactly "+expectedCount+" model part and corresponding relationship");
        }
        GraphicalPackage.Write(excel,changed);
        Check(GraphicalPackage.Read(excel)==changed,"update model already saved by Excel");
        VerifyEditedPackage(1);
        GraphicalPackage.Write(excel,null);
        Check(GraphicalPackage.Read(excel)==null,"clear model already saved by Excel");
        VerifyEditedPackage(0);

        void BadNumbered(string label,Action<ZipArchive> corrupt)
        {
            using var copy=Copy(renamed);
            Update(copy,corrupt);
            Reject(()=>GraphicalPackage.Read(copy),"numbered model with "+label);
            if(!copy.CanRead||copy.Position!=0) throw new Exception("Broken stream after "+label);
        }
        BadNumbered("two numbered model parts",z=>Put(z,unrelated,Text(z,numbered)));
        BadNumbered("both canonical and numbered model parts",z=>{
            Put(z,part,Text(z,numbered));
            Edit(z,rels,r=>r.Add(new XElement(r.Name.Namespace+"Relationship",new XAttribute("Id","rIdCanonical"),
                new XAttribute("Type",relation),new XAttribute("Target","../"+part))));
        });
        BadNumbered("duplicate entry",z=>Put(z,numbered,Wrap("e30="),true));
        BadNumbered("case alias",z=>Put(z,numbered.ToLowerInvariant(),Wrap("e30="),true));
        BadNumbered("aliased relationship",z=>Edit(z,rels,r=>NumberedRel(r).SetAttributeValue("Target","../customXml/./item2.xml")));
        BadNumbered("duplicate relationship",z=>Edit(z,rels,r=>{
            var link=new XElement(NumberedRel(r));
            link.SetAttributeValue("Id","rIdExtra");
            r.Add(link);
        }));
        BadNumbered("missing relationship",z=>Edit(z,rels,r=>NumberedRel(r).Remove()));
        BadNumbered("external relationship",z=>Edit(z,rels,r=>NumberedRel(r).SetAttributeValue("TargetMode","External")));
        BadNumbered("wrong relationship type",z=>Edit(z,rels,r=>NumberedRel(r).SetAttributeValue("Type","invalid")));
        BadNumbered("wrong content type despite XML default",z=>Edit(z,types,r=>r.Add(
            new XElement(r.Name.Namespace+"Override",new XAttribute("PartName","/"+numbered),
                new XAttribute("ContentType","text/plain")))));
        BadNumbered("invalid payload",z=>Put(z,numbered,Wrap("!")));
        BadNumbered("malformed XML",z=>Put(z,numbered,Wrap("e30=")+"<other/>"));
        BadNumbered("missing target",z=>z.GetEntry(numbered).Delete());
        BadNumbered("DTD prohibited",z=>Put(z,numbered,"<!DOCTYPE models [<!ENTITY a 'e30='>]>"+Wrap("&a;")));
        BadNumbered("unexpected element in diagram namespace",z=>Put(z,numbered,Wrap("e30=").Replace("<models ","<other ").Replace("</models>","</other>")));
        using(var ordinary=Copy(original))
        {
            Update(ordinary,z=>{
                Put(z,unrelated,"<!--"+new string('a',90000)+"--><study xmlns=\"urn:research\">"+new string('b',6*1024*1024)+"</study>");
                Put(z,"xl/"+numbered,otherXml);
                Edit(z,rels,r=>{
                    foreach(string target in new[]{"../"+unrelated,numbered})
                        r.Add(new XElement(r.Name.Namespace+"Relationship",new XAttribute("Id",target==numbered?"rIdA":"rIdB"),
                            new XAttribute("Type",relation),new XAttribute("Target",target)));
                });
            });
            Check(GraphicalPackage.Read(ordinary)==null,"large unrelated custom XML and a workbook-relative custom part leave a normal workbook readable");
        }
        Console.WriteLine($"PASS {checks} Graphical Model Designer checks (package)");
        return 0;
    }
}
