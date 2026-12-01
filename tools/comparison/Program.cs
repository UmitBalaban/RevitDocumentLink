using ClosedXML.Excel;

// DocumentLink vs DiRoots feature comparison workbook. Status: Var / Kısmen / Yok / Planlı / Bizde fazla.
// Karar: Tamamla / Ertele / Yapma / - ; Öncelik P1..P3 ; Efor S/M/L.
var rows = new List<string[]>
{
    // Module, DiRoots product > page, Feature, DiRoots, DocumentLink, Our note, Decision, Priority, Effort
    R("Excel Sync","SheetLink > all tabs","Scope: whole model / active view / current selection","Var","Var","Model, Annotation, Elements","-","",""),
    R("Excel Sync","SheetLink > all tabs","Include linked files","Var","Var","0.31.0: Model / Annotation / Spatial; aynı sayfada Source sütunu, kırmızı kilitli satır, import almaz","-","",""),
    R("Excel Sync","SheetLink > all tabs","Export by Type ID (one row per type)","Var","Var","0.24.0: tip başına satır, sadece tip parametreleri; profile kaydediliyor","-","",""),
    R("Excel Sync","SheetLink > all tabs","Hide unchecked, search per list","Var","Var","","-","",""),
    R("Excel Sync","SheetLink > all tabs","Available/Selected parameter lists, reorder = column order","Var","Var","Sürükle-bırak ve kısayollar da var","-","",""),
    R("Excel Sync","SheetLink > all tabs","Colour coding instance / type / read-only","Var","Var","Excel'de de aynı renkler (karar 4)","-","",""),
    R("Excel Sync","SheetLink > all tabs","Right-click: order by instance / type, select all","Var","Var","0.34.0: kategori listesinde sağ tık","-","",""),
    R("Excel Sync","SheetLink > all tabs","Isolate selection in a temporary view","Var","Var","0.30.0: Isolate (geçici), Section box (3D), Reset view eski section box'ı geri koyar","-","",""),
    R("Excel Sync","SheetLink > Model / Elements","Section box filter (3D view, offset)","Var","Var","0.35.0: Inside section box + ofset (mm), Model / Elements","-","",""),
    R("Excel Sync","SheetLink > all tabs","Export Project Standards (Project Info, Object/Line Styles, Families)","Var","Var","0.38.0: tek workbook: Object Styles + Line Styles (düzenle, Id'siz satır yeni stil oluşturur) + Families listesi (salt okunur); Project Info Model sekmesinde","-","",""),
    R("Excel Sync","SheetLink > all tabs","Import Project Information back to the model","Var","Var","0.35.0: Model sekmesinde Project Information kategorisi, normal export/import","-","",""),
    R("Excel Sync","SheetLink > all tabs","Reset selections","Var","Var","","-","",""),
    R("Excel Sync","SheetLink > all tabs","Preview / Edit tab (edit cells, Update Model without Excel)","Var","Var","0.25.0: renkli tablo, tip hücresi tüm tip satırlarına kopyalanır, Preview import","-","",""),
    R("Excel Sync","SheetLink > all tabs","Export options, open file after export, Instructions sheet","Var","Var","","-","",""),
    R("Excel Sync","SheetLink > all tabs","Preview import before Update Model","Var","Var","Değişiklik penceresi: eski → yeni, durum, şüpheli değer uyarısı","-","",""),
    R("Excel Sync","SheetLink > all tabs","Google Drive export / import","Var","Yok","Karar 9: v1'de yok","Yapma","",""),
    R("Excel Sync","SheetLink > Elements","Two-level selection (category > elements)","Var","Var","","-","",""),
    R("Excel Sync","SheetLink > Elements / Spatial","Right-click: select / show / isolate highlighted elements","Var","Var","0.30.0: Select, Show, Isolate, Section box","-","",""),
    R("Excel Sync","SheetLink > Schedules","Right-click: open schedule view","Var","Var","0.34.0","-","",""),
    R("Excel Sync","SheetLink > Schedules","Keep schedule formatting export (read-only file)","Var","Var","0.30.0: metin, birleşik hücreler, font, renk, sütun genişliği; korumalı sayfa","-","",""),
    R("Excel Sync","SheetLink > Schedules","Remove unit symbols on export","Var","Var","0.34.0: formatlı schedule export'unda; normal export zaten birimsiz sayı yazar","-","",""),
    R("Excel Sync","SheetLink > Schedules","Morta export / import","Var","Yok","Kapsam dışı","Yapma","",""),
    R("Excel Sync","SheetLink > Spatial","Rooms / Spaces, create new ones from Excel rows","Var","Var","Hızlı Apply, tek Undo","-","",""),
    R("Excel Sync","SheetLink > PanelLink","Panel schedules (electrical equipment / circuits) to Excel","Var","Var","0.38.0: Excel Sync > Panels sekmesi: panel listesi (dağıtım sistemine göre gruplu), panel + devreleri düzenlenebilir export / import; formatlı export panel başına bir sayfa (schedule yoksa geçici okunur); sağ tık Open panel schedule","-","",""),
    R("Excel Sync","SheetLink > Profile","Profiles: save, save as, import, delete, network location","Var","Var","0.30.0: tüm sekmelerde (Elements = kategori+tip, Schedules = isim)","-","",""),
    R("Excel Sync","SheetLink > limitations","Type values must agree for all rows of a type","Var","Var","ChangeRules testli","-","",""),
    R("Excel Sync","(ours)","Suspicious value warnings, conflict / keep-both workbook handling","-","Bizde fazla","","-","",""),

    R("Parameters","ParaManager > Parameters","Add parameter (name, discipline, type, group, instance/type)","Var","Var","","-","",""),
    R("Parameters","ParaManager > Parameters","Duplicate / delete (single and batch)","Var","Var","","-","",""),
    R("Parameters","ParaManager > Parameters","Show existing parameters toggle","Var","Var","","-","",""),
    R("Parameters","ParaManager > Parameters","Excel export / import (category selector)","Var","Var","Düz .xlsx, Categories sütunu + açılır listeler (makrosuz)","-","",""),
    R("Parameters","ParaManager > Parameters","Shared parameters .txt export / import","Var","Var","Varsayılan Revit'te ayarlı dosya + yedek (karar 24)","-","",""),
    R("Parameters","ParaManager > Categories","Assign categories (group / discipline filter, sub-categories)","Var","Var","Sağ panelde kategori ağacı (karar 23)","-","",""),
    R("Parameters","ParaManager > Categories","Drag categories from one parameter to another","Var","Var","0.35.0: sürükle-bırak (Ctrl = değiştir) + sağ tık kopyala / yapıştır","-","",""),
    R("Parameters","ParaManager > Transfer","Copy parameters between families","Var","Var","5 parametre → 20 family testli","-","",""),
    R("Parameters","ParaManager > Transfer","Prefix / suffix / replace on transferred names","Var","Var","0.12.0'den beri: Rename copies… (prefix, suffix, find/replace)","-","",""),
    R("Parameters","ParaManager > Transfer / Families","Right-click: select / isolate instances of a family","Var","Var","0.34.0: Transfer listelerinde sağ tık","-","",""),
    R("Parameters","ParaManager > Families","Family-only parameters, Excel, shared .txt","Var","Var","Family Parameters sekmesi","-","",""),
    R("Parameters","ParaManager > Families","Nested families: instance / type / nested parameters","Var","Var","Nested sekmesi","-","",""),
    R("Parameters","ParaManager > Shared Editor","Load file, add, duplicate, delete, new GUID, groups, rename, save","Var","Var","","-","",""),
    R("Parameters","(ours)","Which categories a parameter is bound to, at a glance","-","Bizde fazla","","-","",""),

    R("Views","ViewManager > Views","Filter by view type","Var","Var","Solda view tipi listesi + sayılar (karar 26)","-","",""),
    R("Views","ViewManager > Views","Any parameter as a column (header right-click)","Var","Var","0.33.0: Columns… + başlıkta sağ tık; düzenlenebilir, Excel ve profilde","-","",""),
    R("Views","ViewManager > Views","Open / duplicate (3 modes) / delete","Var","Var","","-","",""),
    R("Views","ViewManager > Views","Excel export / import of the view list","Var","Var","0.23.0: açılır listeler, template kilidi uyarıları","-","",""),
    R("Views","ViewManager > Views","Rename, Build Name, V/S sets, clear modifications","Var","Var","Name Builder önizlemeli (karar 27)","-","",""),
    R("Views","ViewManager > View Templates","Duplicate / delete / rename / build name templates","Var","Var","","-","",""),
    R("Views","ViewManager > View Templates","Edit template in Revit's dialog (right-click)","Var","Kısmen","0.34.0: View Templates penceresini açar, ad panoya kopyalanır (API önceden seçemiyor)","-","",""),
    R("Views","ViewManager > View Templates","Filter by discipline / view type, has associated views","Var","Var","Kullanım sayısı sütunu","-","",""),
    R("Views","ViewManager > Template Transfer","Origin / destination templates, property ticks","Var","Var","","-","",""),
    R("Views","ViewManager > Template Transfer","V/G per-item picker (e.g. 12/40 categories)","Var","Var","0.32.0: V/G kategorileri ve filtreler için seçici (12/40)","-","",""),
    R("Views","ViewManager > Template Transfer","Filter mode: add only new / add + overwrite / replace all","Var","Var","0.32.0","-","",""),
    R("Views","ViewManager > Template Transfer","Revit Links V/G overrides","Var","Var","0.36.0: link başına görünüm ayarları (Revit 2024+)","-","",""),
    R("Views","(ours)","Model Display, Sketchy Lines, View Range, Color Scheme copy; greyed non-API settings","-","Bizde fazla","0.17.1","-","",""),
    R("Views","ViewManager > View Range","Levels, offsets, cut plane, batch change, rule warnings","Var","Var","","-","",""),
    R("Views","ViewAligner","Align viewports across sheets","Var","Var","Model koordinatı / viewport konumu, scope box","-","",""),
    R("Views","ViewManager > Profile","Profiles of the column set (save / import / delete)","Var","Var","0.22.0: ad tarifi + filtreler; serbest sütunlar gelince onlar da","-","",""),

    R("Sheets","SheetGen > Sheet List","New from template (count, views, legends, schedules)","Var","Var","50 sheet 5,6 s","-","",""),
    R("Sheets","SheetGen > Sheet List","Duplicate (3 view modes, legends, schedules, revisions, title block values, other title block)","Var","Var","","-","",""),
    R("Sheets","SheetGen > Sheet List","Open / delete, inline number and name, name lock","Var","Var","Silmede sheet'siz kalacak view listesi","-","",""),
    R("Sheets","SheetGen > Sheet List","Rename, Build Number (counter), Build Name","Var","Var","","-","",""),
    R("Sheets","SheetGen > Sheet List","Parameter columns (button / header right-click)","Var","Var","0.34.0: başlıkta sağ tık","-","",""),
    R("Sheets","SheetGen > Sheet List","V/S sets, Excel round-trip, clear modifications / staging","Var","Var","Print set kaydetme de var","-","",""),
    R("Sheets","SheetGen > View list","Add / remove / open views, hide placed views, Excel","Var","Var","Çakışma kontrolü, kopyalayarak yerleştirme, yerleşim sheet'i","-","",""),
    R("Sheets","SheetGen > View list","Filter by sheet template / by set","Var","Var","0.34.0: sheet set + Revit print set filtresi","-","",""),
    R("Sheets","SheetGen > Revision list","Assign revisions per sheet, current revision columns, Excel","Var","Var","Revizyon başına sütun, x ızgarası","-","",""),
    R("Sheets","SheetGen > Revision list","Revision setup","Var","Var","Kendi editörümüz: issued düzenleme, sıralama","-","",""),
    R("Sheets","SheetGen > Placeholders","Create, duplicate, rename/build, Excel, convert to sheets","Var","Var","","-","",""),
    R("Sheets","SheetGen > Placeholders","Parameter columns matching a schedule's fields","Var","Var","0.35.0: Columns from schedule (Sheet List schedule alanları)","-","",""),
    R("Sheets","SheetGen > Profile","Profiles of the column sets","Var","Var","0.22.0: sütunlar, tarifler, ad kilidi, kopyalama seçenekleri; import/export","-","",""),

    R("Families","FamilyReviser > Edit","Batch rename families / types (find-replace, prefix/suffix, scope, Excel)","Var","Var","0.26.0: + regex, name builder, takas (A↔B), tek Undo","-","",""),
    R("Families","FamilyReviser > Edit","Element IDs to CSV","Var","Var","0.26.0; ayrıca örnekleri Revit'te seçme","-","",""),
    R("Families","FamilyReviser > Worksets","Assign worksets per family, rules (save / open), manage worksets","Var","Var","0.27.0: + begins/ends with, parametre alanı, kural önizlemesi (isabet sayısı)","-","",""),
    R("Families","FamilyReviser > Export","Export families to repositories (backups, group by category, subfolder depth)","Var","Var","0.28.0: kütüphane listesi, kategori klasörü, isim parçalarından alt klasör, 4 mevcut-dosya politikası, N yedek, .0001 temizliği","-","",""),
    R("Families","FamilyReviser > Export","Families of linked models, 259-char path check","Var","Var","0.28.0","-","",""),
    R("Families","FamilyReviser > Import","Load families from repositories (tree, versions)","Var","Var","0.34.0: kütüphane / klasör ağacı (açılır gruplar), Revit sürümü","-","",""),
    R("Families","FamilyReviser > Health","Health check: warnings, status, file size, Excel, select","Var","Var","0.29.0: + kural paneli (Off/Warning/Error, profilde): iç içe family sayısı, CAD import, in-place, kullanılmayan tip, zorunlu shared parametre, isim regex, dosya boyutu; kurallar değişince sonuçlar anında güncellenir","-","",""),

    R("Suite","SheetLink / SheetGen / ViewManager > Profile","One shared profile system for all modules (network location)","Var","Var","0.22.0: ortak profil çubuğu (Sheets, Views); Excel Sync kendi formatında","-","",""),
};

var others = new List<string[]>
{
    new[] { "TableGen", "Excel tablolarını Revit'e tablo olarak alma", "Kapsam dışı", "Excel Sync'in tersi yönü; ileride değerlendirilebilir" },
    new[] { "OneParameter", "Elemanlara toplu parametre yazma", "Kısmen bizde", "Excel Sync + Preview/Edit ile karşılanacak" },
    new[] { "QuickViews", "Otomatik view oluşturma (callout, elevation, section)", "Kapsam dışı", "Views modülüne eklenebilir" },
    new[] { "OneFilter", "Kurala göre seç / izole et / renklendir", "Kapsam dışı", "" },
    new[] { "ReOrdering", "Değer sıralama ve renklendirme", "Kapsam dışı", "" },
    new[] { "PointKit", "DXF/ASCII nokta içe/dışa aktarma", "Kapsam dışı", "" },
    new[] { "SectionBoxer", "Section box aracı", "Kapsam dışı", "Excel Sync section box filtresiyle örtüşür" },
    new[] { "Hide in Views", "Seçili view'larda eleman/kategori gizleme", "Kapsam dışı", "" },
};

using var wb = new XLWorkbook();
var headers = new[] { "Modül", "DiRoots ürünü > sayfa", "Özellik", "DiRoots", "DocumentLink", "Bizdeki durum / not", "Karar", "Öncelik", "Efor" };

// Summary
var sum = wb.AddWorksheet("Özet");
sum.Cell(1, 1).Value = "DocumentLink – DiRoots karşılaştırması";
sum.Cell(1, 1).Style.Font.SetBold().Font.FontSize = 14;
sum.Cell(2, 1).Value = $"Hazırlanma: {DateTime.Today:yyyy-MM-dd} · DocumentLink 0.27.0 · Kaynak: docs.dirootsone.diroots.com (SheetLink, ParaManager, ViewManager, ViewAligner, SheetGen, FamilyReviser)";
sum.Cell(2, 1).Style.Font.FontColor = XLColor.Gray;
string[] sh = { "Modül", "Özellik", "Var", "Kısmen", "Yok", "Planlı", "Bizde fazla", "Tamamlanacak", "P1", "P2", "P3", "Ertele", "Yapma" };
for (var c = 0; c < sh.Length; c++) Head(sum.Cell(4, c + 1), sh[c]);
var modules = rows.Select(r => r[0]).Distinct().ToList();
var sr = 5;
foreach (var m in modules.Append("Toplam"))
{
    var set = m == "Toplam" ? rows : rows.Where(r => r[0] == m).ToList();
    object[] v =
    {
        m, set.Count, set.Count(r => r[4] == "Var"), set.Count(r => r[4] == "Kısmen"), set.Count(r => r[4] == "Yok"), set.Count(r => r[4] == "Planlı"),
        set.Count(r => r[4] == "Bizde fazla"), set.Count(r => r[6] == "Tamamla"), set.Count(r => r[7] == "P1"), set.Count(r => r[7] == "P2"),
        set.Count(r => r[7] == "P3"), set.Count(r => r[6] == "Ertele"), set.Count(r => r[6] == "Yapma"),
    };
    for (var c = 0; c < v.Length; c++) sum.Cell(sr, c + 1).Value = XLCellValue.FromObject(v[c]);
    if (m == "Toplam") sum.Row(sr).Style.Font.Bold = true;
    sr++;
}
sum.Cell(sr + 1, 1).Value = "Durum: Var = bizde aynısı var · Kısmen = bir kısmı var · Yok = bizde yok · Planlı = sıradaki modülde · Bizde fazla = DiRoots'ta yok, bizde var";
sum.Cell(sr + 2, 1).Value = "Karar: Tamamla = yapalım · Ertele = v1 sonrası · Yapma = kapsam dışı. Öncelik P1 (önce) – P3. Efor S ≈ yarım gün, M ≈ 1–2 gün, L ≈ 3+ gün.";
sum.Columns().AdjustToContents();
sum.Column(1).Width = 16;

// Comparison
var ws = wb.AddWorksheet("Karşılaştırma");
for (var c = 0; c < headers.Length; c++) Head(ws.Cell(1, c + 1), headers[c]);
var row = 2;
foreach (var r in rows)
{
    for (var c = 0; c < r.Length; c++) ws.Cell(row, c + 1).Value = r[c];
    var status = ws.Cell(row, 5);
    status.Style.Fill.BackgroundColor = r[4] switch
    {
        "Var" => XLColor.FromHtml("#D9F2D9"), "Bizde fazla" => XLColor.FromHtml("#CCE5FF"), "Kısmen" => XLColor.FromHtml("#FFF2CC"),
        "Planlı" => XLColor.FromHtml("#E8E0F5"), _ => XLColor.FromHtml("#F8D7DA"),
    };
    if (r[6] == "Tamamla") ws.Cell(row, 7).Style.Font.Bold = true;
    row++;
}
ws.Range(1, 1, row - 1, headers.Length).SetAutoFilter();
ws.SheetView.FreezeRows(1);
double[] widths = { 12, 30, 60, 9, 13, 60, 11, 9, 7 };
for (var c = 0; c < widths.Length; c++) ws.Column(c + 1).Width = widths[c];
ws.Column(3).Style.Alignment.WrapText = true;
ws.Column(6).Style.Alignment.WrapText = true;
var lists = wb.AddWorksheet("Listeler");
string[][] lv = { new[] { "Var", "Kısmen", "Yok", "Planlı", "Bizde fazla" }, new[] { "Tamamla", "Ertele", "Yapma", "-" }, new[] { "P1", "P2", "P3" }, new[] { "S", "M", "L" } };
for (var i = 0; i < lv.Length; i++) for (var j = 0; j < lv[i].Length; j++) lists.Cell(j + 1, i + 1).Value = lv[i][j];
int[] target = { 5, 7, 8, 9 };
for (var i = 0; i < lv.Length; i++) ws.Range(2, target[i], row + 200, target[i]).CreateDataValidation().List(lists.Range(1, i + 1, lv[i].Length, i + 1), true);
lists.Hide();

// Plan: items to complete, by priority
var plan = wb.AddWorksheet("Tamamlama planı");
string[] ph = { "Sıra", "Öncelik", "Modül", "Özellik", "Efor", "Not" };
for (var c = 0; c < ph.Length; c++) Head(plan.Cell(1, c + 1), ph[c]);
var pr = 2;
foreach (var r in rows.Where(r => r[6] == "Tamamla").OrderBy(r => r[7]).ThenBy(r => r[0] == "Families" ? 1 : 0).ThenBy(r => r[0]))
{
    object[] v = { pr - 1, r[7], r[0], r[2], r[8], r[5] };
    for (var c = 0; c < v.Length; c++) plan.Cell(pr, c + 1).Value = XLCellValue.FromObject(v[c]);
    pr++;
}
plan.SheetView.FreezeRows(1);
double[] pw = { 6, 9, 12, 70, 7, 60 };
for (var c = 0; c < pw.Length; c++) plan.Column(c + 1).Width = pw[c];
plan.Column(4).Style.Alignment.WrapText = true;
plan.Column(6).Style.Alignment.WrapText = true;

// Other DiRoots products
var ot = wb.AddWorksheet("Diğer DiRoots ürünleri");
string[] oh = { "Ürün", "Ne yapar", "Bizdeki karşılığı", "Not" };
for (var c = 0; c < oh.Length; c++) Head(ot.Cell(1, c + 1), oh[c]);
for (var i = 0; i < others.Count; i++) for (var c = 0; c < 4; c++) ot.Cell(i + 2, c + 1).Value = others[i][c];
ot.Columns().AdjustToContents();

var path = args[0];
wb.SaveAs(path);
Console.WriteLine($"{rows.Count} rows, {rows.Count(r => r[6] == "Tamamla")} to complete -> {path}");

static string[] R(params string[] v) => v;
static void Head(IXLCell c, string text)
{
    c.Value = text;
    c.Style.Font.Bold = true;
    c.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
}
