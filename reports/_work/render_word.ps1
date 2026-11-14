# Mo Word de xuat bao cao thanh PDF phuc vu xem bo cuc.
# Can Microsoft Word tren may; khong sua logic cua ung dung benh vien.
$ErrorActionPreference = 'Stop'
$reportPath = 'D:\Doc\[Network Programming]\BaiTap2.2\reports\BaoCao_GiaiThichCode_WinForms_PostgreSQL.docx'
$pdfPath = 'D:\Doc\[Network Programming]\BaiTap2.2\reports\_work\report-qa.pdf'
$wordApp = $null
$reportDoc = $null
try {
    $wordApp = New-Object -ComObject Word.Application
    $wordApp.Visible = $false
    $wordApp.DisplayAlerts = 0
    $reportDoc = $wordApp.Documents.Open($reportPath, $false, $true)
    $reportDoc.Repaginate()
    $pageCount = $reportDoc.ComputeStatistics(2)
    $reportDoc.ExportAsFixedFormat($pdfPath, 17)
    Write-Output "Rendered $pageCount pages to $pdfPath"
} finally {
    if ($null -ne $reportDoc) { $reportDoc.Close(0) }
    if ($null -ne $wordApp) { $wordApp.Quit() }
}
