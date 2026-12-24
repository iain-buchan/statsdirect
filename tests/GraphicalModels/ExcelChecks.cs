using System.Text.Json;
using System.Text.Json.Nodes;
using StatsDirect.UI;
using SpreadsheetGear;
using System.Windows.Forms;

internal static partial class Program
{
    static async Task ExcelSaved(frmMain main,string which)
    {
        Console.WriteLine("EXCEL "+which);
        var input=Path.Combine(fixtures,"excel",which+".xlsx");
        var original=File.ReadAllBytes(input);
        var seed=FromBook(Book("two-models"));
        Check(JsonNode.DeepEquals(seed,FromBook(input)),"complete two-model payload matches original, including geometry, labels, arrows, active ID and anchors");
        string file=CloneBook(input,"excel-"+which+"-"+Guid.NewGuid().ToString("N"));
        var first=seed["active"].ToString();
        var second=seed["models"].AsArray().Single(m=>m["id"].ToString()!=first)["id"].ToString();
        bool deleted=which=="delete", moved=which=="structural"||which=="mac"||which=="heading";
        string sheet=which=="mac"?"Study amended":moved?"Study revised":"Study";
        string columns=moved?"ABDEF":deleted?"AB-CD":"ABCDE";
        string[] headings={"Prior score","Coaching","Practice","Exam score","Survey reply"};
        async Task Inspect(bool edited)
        {
            foreach(string id in new[]{first,second})
            {
                if(id==second)await Change("modelPick",id);
                await WaitJs("q('#modelPick').value==='"+id+"' && q('#modelPick').options.length===3 && document.querySelectorAll('#savedLinks button').length===5","expected diagram selected and both in picker");
                await Expect(id==second?"t('#map').includes('Motivation') && t('#map').includes('Résultat initial')":edited?"t('#map').includes('Practice after Excel')":"t('#map').includes('Practice – Mac workbook')","correct diagram and display labels");
                await Expect(deleted?"t('#stats').includes('4 linked')&&document.querySelectorAll('#savedLinks .unresolved').length===1":"t('#stats').includes('5 linked')&&!q('#savedLinks .unresolved')","link and review counts");
                for(int i=0;i<5;i++){
                    string button="#savedLinks button:nth-child("+(i+1)+")";
                    if(columns[i]=='-'){
                        await Expect("q('"+button+"').classList.contains('unresolved')","only deleted Practice needs review");
                        await Click(button);
                        await Expect("t('#bound').includes('This column was not found')","no fallback to adjacent variable");
                        continue;
                    }
                    string reference=sheet+"!"+columns[i]+"1";
                    await Expect("q('"+button+"').title.includes("+JsonSerializer.Serialize(reference)+")&&q('"+button+" .name').textContent==="+JsonSerializer.Serialize(headings[i]),headings[i]+" resolves to "+reference);
                }
                await Click("#showEffect");
                await Expect("t('#assessment').includes('Sufficient under this DAG')","adjustment recommendation preserved");
            }
            await Change("modelPick",first);
            await WaitJs("q('#modelPick').value==='"+first+"'","returned to primary model");
        }
        for(int pass=0;pass<2;pass++){
            frmSpreadsheetGear grid;
            if(!deleted)grid=await OpenEmbedded(main,file);
            else{
                Check(main.OpenFile(file,false),"opened Excel file with deleted column");
                grid=(frmSpreadsheetGear)main.ActiveMdiChild;
                await WaitJs("t('#stats').includes('4 linked') && t('#stats').endsWith('1 column not found')","one deleted link requires review");
            }
            grid.workbookView.WithLock(()=>{
                var s=grid.workbookView.ActiveWorksheet;
                int value=which=="mac"?42:43;
                Check(s.Name==sheet&&Convert.ToDouble(s.Cells["A2"].Value)==value,"worksheet name and Excel value "+value+" loaded");
                for(int i=0;i<5;i++) if(columns[i]!='-') {
                    string caption=which=="heading"&&i==2?"Practice hours":headings[i];
                    Check(s.Cells[columns[i]+"1"].Text==caption,"grid matches "+caption);
                }
                if(moved)Check(string.IsNullOrEmpty(s.Cells["C1"].Text),"inserted column C is blank");
            });
            await Inspect(false);
            if(pass==0){
                // The workbook's own save in StatsDirect, after Excel: both diagrams stay, with their links where Excel left the columns.
                grid.workbookView.WithLock(()=>grid.workbookView.ActiveWorksheet.Cells["H9"].Value="Saved again in StatsDirect");
                await Wait(()=>Task.FromResult(grid.Dirty),"a worksheet edit follows in StatsDirect");
                Check(grid.SaveContents(),"the workbook saves in StatsDirect");
                var written=FromBook(file);
                foreach(var m in seed["models"].AsArray()){
                    foreach(var v in m["diagram"]["nodes"].AsArray()){
                        if(v["link"] is not JsonObject link)continue;
                        int i=link["column"].ToString()[0]-'A';
                        link["workbook"]=(columns[i]=='-'?"Missing column · ":"")+"Coaching study.xlsx";
                        link["sheet"]=sheet;
                        if(columns[i]!='-')link["column"]=columns[i].ToString();
                    }
                }
                Same(seed,written,"the workbook's own save keeps both diagrams, with only their locations updated");
            }
            Check(!grid.Dirty,"clean workbook before close");
            grid.Close();
            await WaitJs("q('#reader').hidden","test workbook closed");
        }
        await Expect("errorsForTest.length===0","no editor errors");
        Check(original.SequenceEqual(File.ReadAllBytes(input)),"original Excel export unchanged");
    }
}
