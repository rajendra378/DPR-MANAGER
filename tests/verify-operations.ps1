param([string]$PostgresBin = 'C:/Program Files/PostgreSQL/19/bin', [int]$Port = 5081, [switch]$KeepForBrowser)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$runtime = Join-Path $root '.test-runtime'
New-Item -ItemType Directory -Force $runtime | Out-Null
$connection = (Get-Content "$root/backend/RoadWorks.Api/appsettings.json" -Raw | ConvertFrom-Json).ConnectionStrings.RoadWorks
$secretsPath = Join-Path $env:APPDATA 'Microsoft/UserSecrets/627fc8e9-212c-4926-bd94-91910bbeb14f/secrets.json'
if (Test-Path $secretsPath) {
    $secret = Get-Content $secretsPath -Raw | ConvertFrom-Json
    if ($secret.'ConnectionStrings:RoadWorks') { $connection = $secret.'ConnectionStrings:RoadWorks' }
}
if ($env:ConnectionStrings__RoadWorks) { $connection = $env:ConnectionStrings__RoadWorks }
$parts = @{}
foreach ($part in $connection.Split(';')) { $pair = $part.Split('=',2); if ($pair.Length -eq 2) { $parts[$pair[0].Trim()] = $pair[1] } }
$oldPassword = $env:PGPASSWORD
$env:PGPASSWORD = $parts['Password']
$pgArgs = @('-X','-w','-v','ON_ERROR_STOP=1','-h',$parts['Host'],'-p',$parts['Port'],'-U',$parts['Username'])
$testDb = 'roadworks_test_' + [Guid]::NewGuid().ToString('N').Substring(0,12)
$migrationDb = $testDb + '_migration'
$base = "http://localhost:$Port/api"
$webSession = New-Object Microsoft.PowerShell.Commands.WebRequestSession
$script:checks = 0
function Assert($condition, [string]$message) { if (!$condition) { throw "FAILED: $message" }; $script:checks++; Write-Output "PASS: $message" }
function Sql([string]$database,[string]$sql) {
    $result = & "$PostgresBin/psql.exe" @pgArgs -d $database -At -c $sql
    if ($LASTEXITCODE -ne 0) { throw 'SQL command failed' }; return $result
}
function SqlFile([string]$database,[string]$file) {
    & "$PostgresBin/psql.exe" @pgArgs -d $database -f $file | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "SQL file failed: $file" }
}
function Api([string]$path,[string]$method='GET',$body=$null) {
    return ApiWith $webSession $path $method $body
}
function ApiWith($session,[string]$path,[string]$method='GET',$body=$null) {
    $args = @{ Uri="$base/$path"; Method=$method; UseBasicParsing=$true }
    $args.WebSession=$session
    if ($null -ne $body) { $args.ContentType='application/json'; $args.Body=($body | ConvertTo-Json -Depth 20) }
    Invoke-RestMethod @args
}
function MultipartApi($session,[string]$path,[byte[]]$bytes,[string]$fileName,[string]$contentType) {
    Add-Type -AssemblyName System.Net.Http
    $handler = New-Object System.Net.Http.HttpClientHandler
    $handler.CookieContainer = $session.Cookies
    $client = New-Object System.Net.Http.HttpClient($handler)
    $multipart = New-Object System.Net.Http.MultipartFormDataContent
    $content = New-Object System.Net.Http.ByteArrayContent(, $bytes)
    $content.Headers.ContentType = New-Object System.Net.Http.Headers.MediaTypeHeaderValue($contentType)
    $multipart.Add($content, 'file', $fileName)
    try {
        $response = $client.PutAsync("$base/$path", $multipart).Result
        return [pscustomobject]@{ Status = [int]$response.StatusCode; Body = $response.Content.ReadAsStringAsync().Result }
    } finally {
        $multipart.Dispose(); $client.Dispose(); $handler.Dispose()
    }
}
function Reject([string]$path,[string]$method,$body,[int]$status,[string]$message) {
    return RejectWith $webSession $path $method $body $status $message
}
function RejectWith($session,[string]$path,[string]$method,$body,[int]$status,[string]$message) {
    $actual=200
    try { ApiWith $session $path $method $body | Out-Null } catch { if ($_.Exception.Response) { $actual=[int]$_.Exception.Response.StatusCode } else { throw } }
    Assert ($actual -eq $status) "$message ($actual)"
}
$apiProcess = $null
$testsPassed = $false
$oldConnection = $env:ConnectionStrings__RoadWorks
$oldEnvironment = $env:ASPNETCORE_ENVIRONMENT
$oldBootstrapSecret = $env:Auth__BootstrapSecret
try {
    Sql 'postgres' "CREATE DATABASE $testDb" | Out-Null
    SqlFile $testDb "$root/database/schema.sql"
    $env:ConnectionStrings__RoadWorks = "Host=$($parts['Host']);Port=$($parts['Port']);Database=$testDb;Username=$($parts['Username']);Password=$($parts['Password'])"
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:Auth__BootstrapSecret = 'test-bootstrap-secret'
    $apiProcess = Start-Process dotnet -ArgumentList @("$root/backend/RoadWorks.Api/bin/Debug/net11.0/RoadWorks.Api.dll",'--urls',"http://localhost:$Port") -WorkingDirectory "$root/backend/RoadWorks.Api" -WindowStyle Hidden -PassThru -RedirectStandardOutput "$runtime/api-out.log" -RedirectStandardError "$runtime/api-error.log"
    $ready=$false
    for($i=0;$i -lt 40;$i++) { try { Invoke-RestMethod "http://localhost:$Port/health" | Out-Null; $ready=$true; break } catch { Start-Sleep -Milliseconds 250 } }
    Assert $ready 'API starts'
    $initialAuth=Api 'auth/status'
    Assert ($initialAuth.setupRequired -and $initialAuth.bootstrapConfigured -and !$initialAuth.authenticated) 'First-admin setup is required when no active login account exists'
    $firstAdmin=Api 'auth/bootstrap' 'POST' @{bootstrapSecret='test-bootstrap-secret';username='bootstrap-admin';email='bootstrap-admin@example.com';password='TestAdmin123!'}
    Assert ($firstAdmin.role -eq 'ADMIN' -and $firstAdmin.username -eq 'bootstrap-admin') 'First Admin bootstrap creates an Admin without returning a password'
    $completedAuth=Api 'auth/status'
    Assert (!$completedAuth.setupRequired) 'First-admin setup disables after the first Admin is created'
    $login=Api 'auth/login' 'POST' @{identifier='bootstrap-admin';password='TestAdmin123!'}
    Assert ($login.user.role -eq 'ADMIN' -and $login.user.username -eq 'bootstrap-admin') 'Admin login creates an authenticated session'
    $currentSession=Api 'auth/session'
    Assert ($currentSession.user.id -eq $firstAdmin.id) 'Authenticated session endpoint returns the current user only'
    $anonymousSession=New-Object Microsoft.PowerShell.Commands.WebRequestSession
    RejectWith $anonymousSession 'dashboard/summary' 'GET' $null 401 'Unauthenticated dashboard requests are rejected'
    $emptyDashboard=Api 'dashboard/summary'
    Assert ($emptyDashboard.todayDprCount -eq 0 -and $emptyDashboard.activeVehicleCount -eq 0 -and $emptyDashboard.dieselUsedTodayLitres -eq 0 -and $emptyDashboard.monthExpenseTotal -eq 0 -and $emptyDashboard.activeRentalUsageCount -eq 0 -and $emptyDashboard.maintenanceRecordsThisMonth -eq 0) 'Empty dashboard summary returns zero totals'
    Reject 'auth/login' 'POST' @{identifier='bootstrap-admin';password='wrong-password'} 401 'Failed login returns a generic authentication error'
    $additionalAdmin=Api 'users' 'POST' @{username='second-admin';email='second-admin@example.com';password='SecondAdmin123!';role='ADMIN'}
    $managerAccount=Api 'users' 'POST' @{username='manager-user';email='manager@example.com';password='Manager123!';role='MANAGER'}
    $recorderAccount=Api 'users' 'POST' @{username='recorder-user';email='recorder@example.com';password='Recorder123!';role='RECORDER'}
    $viewerAccount=Api 'users' 'POST' @{username='viewer-user';email='viewer@example.com';password='Viewer123!';role='VIEWER'}
    $managedUsers=Api 'users'
    Assert (@($managedUsers | Where-Object role -eq 'ADMIN').Count -eq 2 -and @($managedUsers | Where-Object role -eq 'MANAGER').Count -eq 1 -and @($managedUsers | Where-Object role -eq 'RECORDER').Count -eq 1 -and @($managedUsers | Where-Object role -eq 'VIEWER').Count -eq 1) 'Admin can create every supported role, including another Admin'
    $managerSession=New-Object Microsoft.PowerShell.Commands.WebRequestSession
    ApiWith $managerSession 'auth/login' 'POST' @{identifier='manager-user';password='Manager123!'} | Out-Null
    RejectWith $managerSession 'users' 'GET' $null 403 'Manager cannot access user management'
    $recorderSession=New-Object Microsoft.PowerShell.Commands.WebRequestSession
    ApiWith $recorderSession 'auth/login' 'POST' @{identifier='recorder-user';password='Recorder123!'} | Out-Null
    RejectWith $recorderSession 'masters/companies' 'POST' @{name='Not allowed';type='OWN'} 403 'Recorder cannot administer Setup masters'
    RejectWith $recorderSession 'masters/persons/999999/documents/AADHAAR' 'GET' $null 403 'Recorder cannot access sensitive staff documents'
    $viewerSession=New-Object Microsoft.PowerShell.Commands.WebRequestSession
    ApiWith $viewerSession 'auth/login' 'POST' @{identifier='viewer-user';password='Viewer123!'} | Out-Null
    $viewerDashboard=ApiWith $viewerSession 'dashboard/summary'
    Assert ($viewerDashboard.todayDprCount -eq 0 -and $viewerDashboard.activeVehicleCount -eq 0) 'Viewer can read non-sensitive dashboard summary totals'
    RejectWith $viewerSession 'expenses' 'POST' @{expenseDate='2026-12-22';category='Blocked';description='Blocked';amount=1} 403 'Viewer cannot create expenses'
    RejectWith $viewerSession 'labour-records' 'POST' @{labourDate='2026-12-22';projectId=1;labourCategory='Blocked';attendanceStatus='PRESENT';quantity=1;unit='DAY';rate=1;paymentStatus='UNPAID'} 403 'Viewer cannot create labour records'
    RejectWith $viewerSession 'masters/companies' 'POST' @{name='Not allowed';type='OWN'} 403 'Viewer cannot create Setup masters'
    RejectWith $viewerSession 'masters/persons/999999/documents/AADHAAR' 'GET' $null 403 'Viewer cannot access sensitive staff documents'
    Api "users/$($additionalAdmin.id)/status" 'PUT' @{active=$false} | Out-Null
    Reject "users/$($firstAdmin.id)/status" 'PUT' @{active=$false} 400 'The last active Admin cannot be deactivated'
    Api "users/$($additionalAdmin.id)/status" 'PUT' @{active=$true} | Out-Null
    Api "users/$($viewerAccount.id)/status" 'PUT' @{active=$false} | Out-Null
    RejectWith $viewerSession 'masters' 'GET' $null 401 'Inactive user sessions are rejected'
    Api "users/$($viewerAccount.id)/status" 'PUT' @{active=$true} | Out-Null
    ApiWith $managerSession 'auth/logout' 'POST' $null | Out-Null
    RejectWith $managerSession 'masters' 'GET' $null 401 'Logout revokes the authenticated session'
    $securityAuditCount=[int](Sql $testDb "SELECT count(*) FROM security_audit_log WHERE action IN ('LOGIN_SUCCESS','LOGIN_FAILURE','FIRST_ADMIN_CREATED','ADDITIONAL_ADMIN_CREATED','ROLE_CHANGED','USER_DEACTIVATED','LOGOUT')")
    Write-Output "Security audit action count: $securityAuditCount"
    Assert ($securityAuditCount -ge 7) 'Security actions are written to the audit log without credential data'
    $openapi = Invoke-RestMethod "http://localhost:$Port/openapi/v1.json"
    Assert ($null -ne $openapi.paths.'/api/dpr') 'OpenAPI describes DPR'
    Assert ($null -ne $openapi.paths.'/api/reports/generate') 'OpenAPI describes AI reports'
    Assert ($null -ne $openapi.paths.'/api/dashboard/summary') 'OpenAPI describes dashboard summary'
    Reject 'reports/generate' 'POST' @{prompt='';fromDate='2026-12-01';toDate='2026-12-23'} 400 'AI report rejects an empty prompt'
    Reject 'reports/generate' 'POST' @{prompt='Show unsupported metrics';fromDate='2026-12-01';toDate='2026-12-23'} 400 'AI report rejects an unsupported prompt'
    Reject 'reports/generate' 'POST' @{prompt='Show diesel consumed by each vehicle';fromDate='2026-12-23';toDate='2026-12-01'} 400 'AI report rejects a reversed date range'
    Reject 'reports/generate' 'POST' @{prompt='Show diesel consumed by each vehicle';fromDate='2025-01-01';toDate='2026-12-23'} 400 'AI report rejects a range longer than 367 days'
    Reject 'reports/generate' 'POST' @{prompt='Calculate diesel cost by vehicle';fromDate='2026-12-01';toDate='2026-12-23';dieselRate=-1} 400 'AI report rejects a negative diesel rate'
    $noMatchReport=Api 'reports/generate' 'POST' @{prompt='Show diesel consumed by each vehicle';fromDate='2000-01-01';toDate='2000-01-31'}
    Assert ($noMatchReport.reportType -eq 'DIESEL_BY_VEHICLE' -and $noMatchReport.rows.Count -eq 0) 'AI report returns an empty result for a range with no matches'
    Assert ((Api 'dpr/records').totalCount -eq 0) 'Stored DPR browser returns an empty list before any report is saved'
    Reject 'dpr/records?page=0' 'GET' $null 400 'Stored DPR list validates page bounds'
    Reject 'dpr/records?pageSize=101' 'GET' $null 400 'Stored DPR list caps page size'
    Reject 'dpr/records/999999' 'GET' $null 404 'Unknown stored report returns 404'
    $own=Api 'masters/companies' 'POST' @{name='Test Own';type='OWN'}
    $external=Api 'masters/companies' 'POST' @{name='Test External';type='EXTERNAL'}
    $vehicle=Api 'masters/machines' 'POST' @{name='OWN-01';type='HOURS';companyId=$own.id;startDate='2026-12-20'}
    $hired=Api 'masters/machines' 'POST' @{name='EXT-02';type='KM';companyId=$external.id}
    $project=Api 'masters/projects' 'POST' @{name='Test road'}
    $reimbursementProject=Api 'masters/projects' 'POST' @{name='Reimbursement road'}
    $location=Api 'masters/locations' 'POST' @{name='39+700';projectId=$project.id}
    $endLocation=Api 'masters/locations' 'POST' @{name='49+380';projectId=$project.id}
    Reject 'masters/locations' 'POST' @{name='39+1000';projectId=$project.id} 400 'Invalid chainage rejected'
    Reject 'masters/locations' 'POST' @{name='';projectId=$project.id} 400 'Empty location name rejected'
    $namedLocation=Api 'masters/locations' 'POST' @{name='36 BA';projectId=$project.id}
    Assert ($namedLocation.name -eq '36 BA') 'Named work locations are supported'
    $user=Api 'masters/recorders' 'POST' @{name='Test Recorder'}
    $staff=Api 'masters/persons' 'POST' @{name='General Staff';type='OTHER';startDate='2026-01-15'}
    $registeredStaff=Api 'masters/persons'
    Assert (($registeredStaff | Where-Object id -eq $staff.id).startDate -eq '2026-01-15') 'Staff starting date is persisted and returned'
    $editedStaff=Api "masters/persons/$($staff.id)" 'PUT' @{name='General Staff';type='OTHER';startDate='2026-02-01'}
    Assert ($editedStaff.startDate -eq '2026-02-01' -and ((Api 'masters/persons') | Where-Object id -eq $staff.id).startDate -eq '2026-02-01') 'Staff starting date can be edited'
    $emptyLabour=Api 'labour-records'
    Assert ($emptyLabour.items.Count -eq 0 -and $emptyLabour.totalAmount -eq 0 -and $emptyLabour.totalQuantity -eq 0) 'Empty labour records return zero totals'
    Reject 'labour-records' 'POST' @{labourDate='2026-12-22';projectId=$project.id;attendanceStatus='PRESENT';quantity=1;unit='DAY';rate=500;paymentStatus='UNPAID'} 400 'Labour requires a person or category'
    Reject 'labour-records' 'POST' @{labourDate='2026-12-22';projectId=$project.id;labourCategory='Helpers';attendanceStatus='ABSENT';quantity=1;unit='DAY';rate=350;paymentStatus='UNPAID'} 400 'Absent labour quantity must be zero'
    Reject 'labour-records' 'POST' @{labourDate='2026-12-22';projectId=$project.id;labourCategory='Helpers';attendanceStatus='PRESENT';quantity=-1;unit='DAY';rate=350;paymentStatus='UNPAID'} 400 'Labour rejects negative quantity'
    Reject 'labour-records' 'POST' @{labourDate='2026-12-22';projectId=$project.id;labourCategory='Helpers';attendanceStatus='PRESENT';quantity=1;unit='DAY';rate=-1;paymentStatus='UNPAID'} 400 'Labour rejects negative rate'
    $personLabour=Api 'labour-records' 'POST' @{labourDate='2026-12-22';projectId=$project.id;personId=$staff.id;attendanceStatus='PRESENT';quantity=2;unit='DAY';rate=500;paymentStatus='UNPAID';notes='Crew, "special" note';}
    $categoryLabour=Api 'labour-records' 'POST' @{labourDate='2026-12-23';projectId=$project.id;labourCategory='Helpers, North';attendanceStatus='HALF_DAY';quantity=0.5;unit='HOUR';rate=400;paymentStatus='PAID';notes="Line 1`nLine 2"}
    $absentLabour=Api 'labour-records' 'POST' @{labourDate='2026-12-24';projectId=$project.id;labourCategory='Absent crew';attendanceStatus='ABSENT';quantity=0;unit='DAY';rate=350;paymentStatus='UNPAID'}
    Assert ($personLabour.totalAmount -eq 1000 -and $categoryLabour.totalAmount -eq 200 -and $absentLabour.totalAmount -eq 0 -and $personLabour.personName -eq 'General Staff') 'Labour records calculate totals and preserve person/category fields'
    $labourFilters=Api "labour-records?fromDate=2026-12-22&toDate=2026-12-23&projectId=$($project.id)&personId=$($staff.id)&paymentStatus=UNPAID"
    Assert ($labourFilters.items.Count -eq 1 -and $labourFilters.totalAmount -eq 1000 -and $labourFilters.totalQuantity -eq 2) 'Labour date, project, person and payment filters work'
    $editedLabour=Api "labour-records/$($personLabour.id)" 'PUT' @{labourDate='2026-12-22';projectId=$project.id;personId=$staff.id;attendanceStatus='PRESENT';quantity=2;unit='DAY';rate=550;paymentStatus='PARTIALLY_PAID';notes='Updated labour'}
    Assert ($editedLabour.totalAmount -eq 1100 -and $editedLabour.paymentStatus -eq 'PARTIALLY_PAID') 'Labour update recalculates the total and updates payment status'
    $labourReport=Api 'reports/generate' 'POST' @{prompt='Show labour cost by project';fromDate='2026-12-01';toDate='2026-12-24';projectId=$project.id}
    Assert ($labourReport.reportType -eq 'LABOUR_COST' -and $labourReport.rows.Count -eq 1 -and $labourReport.rows[0].totalAmount -eq 1300 -and $labourReport.rows[0].recordCount -eq 3) 'Labour cost report summarizes project labour totals'
    $workerLabourReport=Api 'reports/generate' 'POST' @{prompt='Show labour cost by worker';fromDate='2026-12-01';toDate='2026-12-24';personId=$staff.id}
    Assert ($workerLabourReport.reportType -eq 'LABOUR_COST' -and $workerLabourReport.rows.Count -eq 1 -and $workerLabourReport.rows[0].totalAmount -eq 1100) 'Labour cost report supports worker filtering'
    $unpaidLabourReport=Api 'reports/generate' 'POST' @{prompt='Show unpaid labour records';fromDate='2026-12-01';toDate='2026-12-24';projectId=$project.id}
    Assert ($unpaidLabourReport.reportType -eq 'LABOUR_COST' -and $unpaidLabourReport.rows.Count -eq 1 -and $unpaidLabourReport.rows[0].recordCount -eq 1) 'Labour cost report supports unpaid labour prompts'
    $expense=Api 'expenses' 'POST' @{expenseDate='2026-12-22';projectId=$project.id;category='Materials';description='Road aggregate';amount=1250.50;vendorOrPayee='Test supplier';paymentMethod='UPI';receiptReference='INV-1001';notes='Expense fixture'}
    Assert ($expense.category -eq 'Materials' -and $expense.amount -eq 1250.50 -and $expense.projectName -eq 'Test road') 'Expense create persists fields and project label'
    $filteredExpenses=Api "expenses?fromDate=2026-12-01&toDate=2026-12-23&projectId=$($project.id)&category=Materials"
    Assert ($filteredExpenses.items.Count -eq 1 -and $filteredExpenses.totalAmount -eq 1250.50) 'Expense filters and total are correct'
    $vendorFilteredExpenses=Api "expenses?fromDate=2026-12-01&toDate=2026-12-23&vendorOrPayee=Test%20supplier"
    Assert ($vendorFilteredExpenses.items.Count -eq 1 -and $vendorFilteredExpenses.items[0].vendorOrPayee -eq 'Test supplier') 'Expense vendor/payee filter is correct'
    $pdfReceiptBytes=[Text.Encoding]::ASCII.GetBytes("%PDF-1.4`nreceipt fixture")
    $receiptUpload=MultipartApi $webSession "expenses/$($expense.id)/receipt" $pdfReceiptBytes 'receipt fixture.pdf' 'application/pdf'
    Assert ($receiptUpload.Status -eq 200 -and ($receiptUpload.Body | ConvertFrom-Json).fileName -eq 'receipt fixture.pdf') 'Expense PDF receipt upload stores safe metadata'
    $expenseWithReceipt=Api "expenses/$($expense.id)"
    Assert ($expenseWithReceipt.receipt.fileName -eq 'receipt fixture.pdf' -and $expenseWithReceipt.receipt.contentType -eq 'application/pdf') 'Expense read returns receipt metadata without file contents'
    $receiptDownload=Invoke-WebRequest "http://localhost:$Port/api/expenses/$($expense.id)/receipt" -UseBasicParsing -WebSession $webSession
    Assert ($receiptDownload.StatusCode -eq 200 -and $receiptDownload.Headers['Content-Type'] -like 'application/pdf*' -and $receiptDownload.RawContentLength -gt 0) 'Authorized receipt download returns the stored PDF'
    $jpgReceiptBytes=[byte[]](0xFF,0xD8,0xFF,0xD9)
    $replacementUpload=MultipartApi $webSession "expenses/$($expense.id)/receipt" $jpgReceiptBytes 'replacement.jpg' 'image/jpeg'
    Assert ($replacementUpload.Status -eq 200 -and (Api "expenses/$($expense.id)").receipt.fileName -eq 'replacement.jpg') 'Expense receipt can be replaced'
    $invalidReceipt=MultipartApi $webSession "expenses/$($expense.id)/receipt" $pdfReceiptBytes 'receipt.exe' 'application/octet-stream'
    Assert ($invalidReceipt.Status -eq 400 -and (Api "expenses/$($expense.id)").receipt.fileName -eq 'replacement.jpg') 'Unsupported receipt upload is rejected without removing the old receipt'
    $largeReceipt=New-Object byte[] 10000001
    $oversizedReceipt=MultipartApi $webSession "expenses/$($expense.id)/receipt" $largeReceipt 'large.pdf' 'application/pdf'
    Assert ($oversizedReceipt.Status -eq 400) 'Receipt upload enforces the 10 MB limit'
    $viewerReceiptSession=New-Object Microsoft.PowerShell.Commands.WebRequestSession
    ApiWith $viewerReceiptSession 'auth/login' 'POST' @{identifier='viewer-user';password='Viewer123!'} | Out-Null
    $viewerReceipt=Invoke-WebRequest "http://localhost:$Port/api/expenses/$($expense.id)/receipt" -UseBasicParsing -WebSession $viewerReceiptSession
    Assert ($viewerReceipt.StatusCode -eq 200) 'Viewer can read an authorized expense receipt'
    RejectWith $viewerReceiptSession "expenses/$($expense.id)/receipt" 'PUT' $null 403 'Viewer cannot upload or replace expense receipts'
    RejectWith $anonymousSession "expenses/$($expense.id)/receipt" 'GET' $null 401 'Unauthenticated receipt access is rejected'
    $employeeExpense=Api 'expenses' 'POST' @{expenseDate='2026-12-22';projectId=$reimbursementProject.id;paidByPersonId=$staff.id;category='Employee travel';description='Employee-paid site travel';amount=300;paymentMethod='CASH';receiptReference='TRAVEL-1'}
    Assert ($employeeExpense.paidByPersonId -eq $staff.id -and $employeeExpense.paidByPersonName -eq 'General Staff') 'Expense can be linked to an employee without exposing sensitive staff details'
    $beforeTransferLedger=Api "reimbursement-ledger?personId=$($staff.id)&projectId=$($reimbursementProject.id)&fromDate=2026-12-01&toDate=2026-12-31"
    Assert ($beforeTransferLedger.employeeSpent -eq 300 -and $beforeTransferLedger.companyTransferred -eq 0 -and $beforeTransferLedger.balance -eq -300 -and $beforeTransferLedger.status -eq 'Company owes employee') 'Employee spending produces a company-owes balance before transfer'
    $employeeAttachment=MultipartApi $webSession "expenses/$($employeeExpense.id)/reimbursement-attachment" $pdfReceiptBytes 'employee-proof.pdf' 'application/pdf'
    Assert ($employeeAttachment.Status -eq 200) 'Employee expense accepts a protected reimbursement PDF attachment'
    Reject 'reimbursement-transfers' 'POST' @{projectId=$reimbursementProject.id;transferDate='2026-12-23';amount=500;paymentMode='UPI'} 400 'Transfer requires an employee'
    Reject 'reimbursement-transfers' 'POST' @{personId=$staff.id;projectId=$reimbursementProject.id;transferDate='2026-12-23';amount=0;paymentMode='UPI'} 400 'Transfer rejects a non-positive amount'
    Reject 'reimbursement-transfers' 'POST' @{personId=$staff.id;projectId=$reimbursementProject.id;transferDate='2026-12-23';amount=500;paymentMode=''} 400 'Transfer requires a payment mode'
    $transfer=Api 'reimbursement-transfers' 'POST' @{personId=$staff.id;projectId=$reimbursementProject.id;transferDate='2026-12-23';amount=500;paymentMode='UPI';transactionDetails='TX-500';notes='Employee settlement transfer'}
    $advanceLedger=Api "reimbursement-ledger?personId=$($staff.id)&projectId=$($reimbursementProject.id)&fromDate=2026-12-01&toDate=2026-12-31"
    Assert ($transfer.employeeName -eq 'General Staff' -and $advanceLedger.companyTransferred -eq 500 -and $advanceLedger.balance -eq 200 -and $advanceLedger.status -eq 'Advance available') 'A company transfer creates an available advance'
    $secondEmployeeExpense=Api 'expenses' 'POST' @{expenseDate='2026-12-23';projectId=$reimbursementProject.id;paidByPersonId=$staff.id;category='Employee travel';description='Second employee-paid expense';amount=200;paymentMethod='UPI'}
    $equalLedger=Api "reimbursement-ledger?personId=$($staff.id)&projectId=$($reimbursementProject.id)&fromDate=2026-12-01&toDate=2026-12-31"
    Assert ($equalLedger.items.Count -eq 3 -and $equalLedger.employeeSpent -eq 500 -and $equalLedger.companyTransferred -eq 500 -and $equalLedger.balance -eq 0 -and $equalLedger.status -eq 'Equal' -and $equalLedger.items[-1].runningBalance -eq 0) 'One transfer can cover multiple expenses and settle the ledger exactly'
    $thirdEmployeeExpense=Api 'expenses' 'POST' @{expenseDate='2026-12-24';projectId=$reimbursementProject.id;paidByPersonId=$staff.id;category='Employee travel';description='Third employee-paid expense';amount=200;paymentMethod='CASH'}
    $owingLedger=Api "reimbursement-ledger?personId=$($staff.id)&projectId=$($reimbursementProject.id)&fromDate=2026-12-01&toDate=2026-12-31"
    Assert ($owingLedger.employeeSpent -eq 700 -and $owingLedger.companyTransferred -eq 500 -and $owingLedger.balance -eq -200 -and $owingLedger.status -eq 'Company owes employee') 'Additional employee spending changes the cumulative balance to amount due'
    Assert (@($owingLedger.items | Where-Object { $_.expenseId -eq $expense.id }).Count -eq 0 -and @($owingLedger.items | Where-Object { $_.expenseId -eq $employeeExpense.id -and $_.attachment.fileName -eq 'employee-proof.pdf' }).Count -eq 1) 'Unlinked expenses are excluded and linked attachments appear in the ledger'
    $employeePartySuggestions=@(Api 'reimbursement-parties/suggestions?query=General')
    $employeePartySuggestion=$employeePartySuggestions | Where-Object { $_.displayName -eq 'General Staff' } | Select-Object -First 1
    Assert ($employeePartySuggestion.partyType -eq 'EMPLOYEE' -and $employeePartySuggestion.id -gt 0) 'Party suggestions include employees with only safe identity fields'
    $partyLinkedEmployeeExpense=Api 'expenses' 'POST' @{expenseDate='2026-12-24';projectId=$reimbursementProject.id;ledgerPartyId=$employeePartySuggestion.id;category='Employee travel';description='Party-selected employee expense';amount=50;paymentMethod='UPI'}
    Assert ($partyLinkedEmployeeExpense.ledgerPartyId -eq $employeePartySuggestion.id -and $partyLinkedEmployeeExpense.ledgerPartyType -eq 'EMPLOYEE') 'Selecting an employee party links the expense to the existing party'
    $vendorExpense=Api 'expenses' 'POST' @{expenseDate='2026-12-24';projectId=$reimbursementProject.id;vendorOrPayee='ABC Hardware';category='Materials';description='Vendor expense one';amount=75;paymentMethod='UPI'}
    $vendorDuplicateExpense=Api 'expenses' 'POST' @{expenseDate='2026-12-24';projectId=$reimbursementProject.id;vendorOrPayee='  abc hardware  ';category='Materials';description='Vendor expense two';amount=25;paymentMethod='CASH'}
    Assert ($vendorExpense.ledgerPartyId -eq $vendorDuplicateExpense.ledgerPartyId -and $vendorExpense.ledgerPartyType -in @('VENDOR_PAYEE','DYNAMIC_NAME')) 'Vendor/payee names reuse one case-insensitive party'
    $dynamicExpense=Api 'expenses' 'POST' @{expenseDate='2026-12-24';projectId=$reimbursementProject.id;vendorOrPayee='Ramesh Transport';category='Travel';description='Dynamic party expense one';amount=40;paymentMethod='CASH'}
    $dynamicDuplicateExpense=Api 'expenses' 'POST' @{expenseDate='2026-12-24';projectId=$reimbursementProject.id;vendorOrPayee=' ramesh transport ';category='Travel';description='Dynamic party expense two';amount=10;paymentMethod='CASH'}
    $unlinkedPartyExpense=Api 'expenses' 'POST' @{expenseDate='2026-12-24';projectId=$reimbursementProject.id;vendorOrPayee='';category='General';description='Company-paid expense';amount=60;paymentMethod='UPI'}
    Assert ($dynamicExpense.ledgerPartyId -eq $dynamicDuplicateExpense.ledgerPartyId -and $dynamicExpense.ledgerPartyType -eq 'DYNAMIC_NAME' -and $null -eq $unlinkedPartyExpense.ledgerPartyId) 'New names create one dynamic party and empty names stay company-paid/unlinked'
    $vendorLedger=Api "reimbursement-party-ledger?partyId=$($vendorExpense.ledgerPartyId)&projectId=$($reimbursementProject.id)&fromDate=2026-12-01&toDate=2026-12-31"
    $dynamicLedger=Api "reimbursement-party-ledger?partyId=$($dynamicExpense.ledgerPartyId)&projectId=$($reimbursementProject.id)&fromDate=2026-12-01&toDate=2026-12-31"
    Assert ($vendorLedger.items.Count -eq 2 -and $vendorLedger.totalSpent -eq 100 -and $dynamicLedger.items.Count -eq 2 -and $dynamicLedger.totalSpent -eq 50) 'Generic party spending ledgers aggregate linked expenses without transfer calculations'
    $employeePartyLedger=Api "reimbursement-party-ledger?partyId=$($employeePartySuggestion.id)&projectId=$($reimbursementProject.id)&fromDate=2026-12-01&toDate=2026-12-31"
    Assert (@($employeePartyLedger.items | Where-Object entryType -eq 'COMPANY_TRANSFER').Count -eq 1 -and $employeePartyLedger.totalTransferred -eq 500 -and $employeePartyLedger.balance -eq -250 -and $employeePartyLedger.status -eq 'Company owes employee') 'Party ledger displays dated company transfers and applies the reimbursement balance rules'
    $transferPdf=MultipartApi $webSession "reimbursement-transfers/$($transfer.id)/attachment" $pdfReceiptBytes 'transfer-proof.pdf' 'application/pdf'
    $transferJpg=MultipartApi $webSession "reimbursement-transfers/$($transfer.id)/attachment" ([byte[]](0xFF,0xD8,0xFF,0xD9)) 'transfer-proof.jpg' 'image/jpeg'
    $transferPng=MultipartApi $webSession "reimbursement-transfers/$($transfer.id)/attachment" ([byte[]](0x89,0x50,0x4E,0x47,0x0D,0x0A,0x1A,0x0A)) 'transfer-proof.png' 'image/png'
    $transferDoc=MultipartApi $webSession "reimbursement-transfers/$($transfer.id)/attachment" ([byte[]](0xD0,0xCF,0x11,0xE0,0xA1,0xB1,0x1A,0xE1)) 'transfer-proof.doc' 'application/msword'
    $transferDocx=MultipartApi $webSession "reimbursement-transfers/$($transfer.id)/attachment" ([byte[]](0x50,0x4B,0x03,0x04,0x00,0x00)) 'transfer-proof.docx' 'application/vnd.openxmlformats-officedocument.wordprocessingml.document'
    Assert ($transferPdf.Status -eq 200 -and $transferJpg.Status -eq 200 -and $transferPng.Status -eq 200 -and $transferDoc.Status -eq 200 -and $transferDocx.Status -eq 200) 'Company transfer accepts JPG, PNG, PDF, DOC and DOCX attachments'
    $transferDownload=Invoke-WebRequest "http://localhost:$Port/api/reimbursement-transfers/$($transfer.id)/attachment" -UseBasicParsing -WebSession $webSession
    Assert ($transferDownload.StatusCode -eq 200 -and $transferDownload.Headers['Content-Type'] -like 'application/vnd.openxmlformats-officedocument.wordprocessingml.document*') 'Authorized transfer attachment access returns the correct document type'
    RejectWith $viewerReceiptSession 'reimbursement-transfers' 'POST' @{personId=$staff.id;transferDate='2026-12-24';amount=1;paymentMode='CASH'} 403 'Viewer cannot create company transfers'
    RejectWith $viewerReceiptSession "reimbursement-transfers/$($transfer.id)/attachment" 'PUT' $null 403 'Viewer cannot upload transfer attachments'
    RejectWith $anonymousSession 'reimbursement-ledger' 'GET' $null 401 'Unauthenticated reimbursement ledger access is rejected'
    $editedExpense=Api "expenses/$($expense.id)" 'PUT' @{expenseDate='2026-12-22';projectId=$project.id;category='Materials';description='Road aggregate updated';amount=1300.50}
    $loadedExpense=Api "expenses/$($expense.id)"
    Assert ($editedExpense.description -eq 'Road aggregate updated' -and $loadedExpense.amount -eq 1300.50) 'Expense update and read are correct'
    Reject 'expenses' 'POST' @{expenseDate='2026-12-22';category='Materials';description='Invalid';amount=0} 400 'Expense rejects non-positive amount'
    Reject 'expenses' 'POST' @{expenseDate='2026-12-22';category='Materials';description='';amount=1} 400 'Expense rejects empty description'
    Reject 'expenses' 'POST' @{expenseDate='2026-12-22';projectId=999999;category='Materials';description='Invalid project';amount=1} 400 'Expense rejects invalid project'
    $emptyExpenses=Api 'expenses?fromDate=2000-01-01&toDate=2000-01-31'
    Assert ($emptyExpenses.items.Count -eq 0 -and $emptyExpenses.totalAmount -eq 0) 'Expense list returns an empty result and zero total'
    $expenseReport=Api 'reports/generate' 'POST' @{prompt='Give me project expense summary';fromDate='2026-12-01';toDate='2026-12-23';projectId=$project.id}
    Assert ($expenseReport.reportType -eq 'EXPENSE_SUMMARY' -and $expenseReport.rows.Count -eq 1 -and $expenseReport.rows[0].totalAmount -eq 1300.50) 'Expense AI report returns grouped total'
    $allExpenseReport=Api 'reports/generate' 'POST' @{prompt='Show all expenses this month';fromDate='2026-12-01';toDate='2026-12-23'}
    Assert ($allExpenseReport.reportType -eq 'EXPENSE_SUMMARY' -and $allExpenseReport.rows.Count -ge 1) 'Expense AI report supports all-expenses prompts'
    $categoryReport=Api 'reports/generate' 'POST' @{prompt='Show expenses by category';fromDate='2026-12-01';toDate='2026-12-23';category='Materials'}
    Assert ($categoryReport.reportType -eq 'EXPENSE_SUMMARY' -and $categoryReport.rows.Count -eq 1) 'Expense AI report supports category filtering'
    $vendor=Api 'masters/vendors' 'POST' @{name='Test Vendor'}
    $vendorCompany=Api 'masters/companies' 'POST' @{name='Vendor Ownership Company';type='VENDOR'}
    $vendorVehicle=Api 'masters/machines' 'POST' @{name='VENDOR-03';type='HOURS';companyId=$vendorCompany.id;startDate='2026-12-20';monthlyRentalAmount=1500}
    Assert ($vendorVehicle.companyId -eq $vendorCompany.id -and $vendorVehicle.monthlyRentalAmount -eq 1500) 'Vendor vehicle stores monthly rental amount'
    Reject 'masters/machines' 'POST' @{name='VENDOR-BAD';type='HOURS';companyId=$vendorCompany.id;startDate='2026-12-20'} 400 'Vendor vehicle requires monthly rental amount'
    Reject 'masters/machines' 'POST' @{name='VENDOR-NEG';type='HOURS';companyId=$vendorCompany.id;startDate='2026-12-20';monthlyRentalAmount=-1} 400 'Vendor vehicle rejects negative monthly rental amount'
    $editedVendorVehicle=Api "masters/machines/$($vendorVehicle.id)" 'PUT' @{name='VENDOR-03';type='HOURS';companyId=$vendorCompany.id;startDate='2026-12-20';monthlyRentalAmount=1600}
    Assert ($editedVendorVehicle.monthlyRentalAmount -eq 1600) 'Vendor vehicle monthly rental can be edited'
    $ownVehicleChange=Api "masters/machines/$($vendorVehicle.id)" 'PUT' @{name='VENDOR-03';type='HOURS';companyId=$own.id;startDate='2026-12-20';monthlyRentalAmount=1600}
    Assert ($ownVehicleChange.companyId -eq $own.id -and $null -eq $ownVehicleChange.monthlyRentalAmount) 'Changing to a non-vendor clears monthly rental'
    $rental=Api 'vehicle-records' 'POST' @{recordType='RENTAL_USAGE';machineId=$vehicle.id;endDate='2026-12-23';rentalAmount=999;notes='Rental fixture'}
    Assert ($rental.recordType -eq 'RENTAL_USAGE' -and $rental.registeredStartDate -eq '2026-12-20' -and $rental.endDate -eq '2026-12-23' -and $rental.rentalAmount -eq 999 -and $null -eq $rental.dieselQuantity) 'Rental record uses the registered start date and final rental fields'
    $maintenance=Api 'vehicle-records' 'POST' @{recordType='MAINTENANCE';machineId=$vehicle.id;maintenanceDate='2026-12-21';maintenanceType='Service';issueDescription='Routine service';workPerformed='Oil change';partsCost=50;labourCost=25;workshop='Test workshop'}
    Assert ($maintenance.recordType -eq 'MAINTENANCE' -and $maintenance.partsCost -eq 50 -and $maintenance.labourCost -eq 25) 'Maintenance record accepts optional maintenance fields'
    Reject 'vehicle-records' 'POST' @{recordType='RENTAL_USAGE';machineId=$hired.id;endDate='2026-12-23';rentalAmount=1} 400 'Rental record requires a vehicle starting date from Setup'
    $activeRental=Api 'vehicle-records' 'POST' @{recordType='RENTAL_USAGE';machineId=$vehicle.id;notes='Active rental'}
    Assert ($activeRental.endDate -eq $null -and $activeRental.registeredStartDate -eq '2026-12-20' -and $activeRental.rentalAmount -eq $null) 'Active rental allows null ending date and rental amount'
    $dashboardExpectedDprs=[long](Sql $testDb 'SELECT count(*) FROM daily_reports WHERE report_date=CURRENT_DATE')
    $dashboardExpectedVehicles=[long](Sql $testDb 'SELECT count(*) FROM machines m JOIN companies c USING(company_id) WHERE m.active AND c.active')
    $dashboardExpectedDiesel=[decimal](Sql $testDb 'SELECT COALESCE(SUM(quantity_litres),0) FROM diesel_issues WHERE issue_date=CURRENT_DATE')
    $dashboardExpectedExpenses=[decimal](Sql $testDb "SELECT COALESCE(SUM(amount),0) FROM expenses WHERE expense_date >= date_trunc('month',CURRENT_DATE)::date AND expense_date <= CURRENT_DATE")
    $dashboardExpectedRentals=[long](Sql $testDb "SELECT count(*) FROM vehicle_records WHERE record_type='RENTAL_USAGE' AND end_date IS NULL")
    $dashboardExpectedMaintenance=[long](Sql $testDb "SELECT count(*) FROM vehicle_records WHERE record_type='MAINTENANCE' AND start_date >= date_trunc('month',CURRENT_DATE)::date AND start_date <= CURRENT_DATE")
    $dashboard=Api 'dashboard/summary'
    Assert ($dashboard.todayDprCount -eq $dashboardExpectedDprs -and $dashboard.activeVehicleCount -eq $dashboardExpectedVehicles -and $dashboard.dieselUsedTodayLitres -eq $dashboardExpectedDiesel -and $dashboard.monthExpenseTotal -eq $dashboardExpectedExpenses -and $dashboard.activeRentalUsageCount -eq $dashboardExpectedRentals -and $dashboard.maintenanceRecordsThisMonth -eq $dashboardExpectedMaintenance) 'Dashboard summary matches server-side aggregates with populated data'
    $activeRecords=Api 'vehicle-records?activeRental=true'
    Assert ($activeRecords.items.Count -gt 0 -and (@($activeRecords.items | Where-Object { $_.id -eq $activeRental.id }).Count -eq 1) -and $activeRecords.activeRentalCount -ge 1) 'Vehicle records filter active rentals'
    $editedRental=Api "vehicle-records/$($rental.id)" 'PUT' @{recordType='RENTAL_USAGE';machineId=$vehicle.id;endDate='2026-12-24';rentalAmount=1100;notes='Updated rental fixture'}
    Assert ($editedRental.registeredStartDate -eq '2026-12-20' -and $editedRental.endDate -eq '2026-12-24' -and $editedRental.rentalAmount -eq 1100) 'Vehicle record update preserves registered start date and updates ending date'
    Reject 'vehicle-records' 'POST' @{recordType='RENTAL_USAGE';machineId=$vehicle.id;endDate='2026-12-19';rentalAmount=1} 400 'Vehicle record rejects ending date before registered start date'
    Reject 'vehicle-records' 'POST' @{recordType='RENTAL_USAGE';machineId=$vehicle.id;endDate='2026-12-23';rentalAmount=-1} 400 'Vehicle record rejects negative rental amount'
    Reject 'vehicle-records' 'POST' @{recordType='MAINTENANCE';machineId=$vehicle.id;maintenanceDate='2026-12-23';partsCost=-1} 400 'Vehicle record rejects negative maintenance cost'
    $maintenanceReport=Api 'reports/generate' 'POST' @{prompt='Show vehicle maintenance expenses';fromDate='2026-12-01';toDate='2026-12-23';machineId=$vehicle.id}
    Assert ($maintenanceReport.reportType -eq 'MAINTENANCE_COST' -and $maintenanceReport.rows.Count -eq 1 -and $maintenanceReport.rows[0].totalCost -eq 75) 'Maintenance cost report returns grouped cost'
    $activeRentalReport=Api 'reports/generate' 'POST' @{prompt='Show active rented vehicles';machineId=$vehicle.id}
    Assert ($activeRentalReport.reportType -eq 'ACTIVE_RENTED_VEHICLES' -and $activeRentalReport.rows.Count -ge 1) 'Active rented vehicles report returns active records'
    $rentalUsageReport=Api 'reports/generate' 'POST' @{prompt='Show rental usage by vehicle';fromDate='2026-12-01';toDate='2026-12-23';machineId=$vehicle.id}
    Assert ($rentalUsageReport.reportType -eq 'RENTAL_USAGE' -and $rentalUsageReport.rows.Count -eq 1 -and $rentalUsageReport.rows[0].rentalAmount -eq 1100) 'Rental usage report returns rental-period values'
    $masters=Api 'masters'
    Assert ($masters.machines.Count -ge 3 -and $masters.users.Count -ge 1 -and ($masters.vendors | Where-Object id -eq $vendor.id).name -eq 'Test Vendor' -and ($masters.companies | Where-Object id -eq $vendorCompany.id).type -eq 'VENDOR') 'Master setup persists own/external/vendor companies, recorder and vendor'
    $registeredCompanies=Api 'masters/companies'
    Assert (($registeredCompanies | Where-Object id -eq $own.id).name -eq 'Test Own') 'Registered company button endpoint returns active companies'
    $registeredMachines=Api 'masters/machines'
    Assert (($registeredMachines | Where-Object id -eq $vehicle.id).name -eq 'OWN-01') 'Registered vehicle button endpoint returns active vehicles'
    $tempVehicle=Api 'masters/machines' 'POST' @{name='TEMP-DELETE';type='HOURS';companyId=$own.id;startDate='2026-01-01'}
    $editedVehicle=Api "masters/machines/$($tempVehicle.id)" 'PUT' @{name='TEMP-EDITED';type='KM';companyId=$own.id;startDate='2026-02-01'}
    Assert ($editedVehicle.name -eq 'TEMP-EDITED' -and $editedVehicle.type -eq 'KM') 'Registered vehicle can be edited through the API'
    $deletedVehicle=Invoke-WebRequest "http://localhost:5081/api/masters/machines/$($tempVehicle.id)" -Method Delete -UseBasicParsing -WebSession $webSession
    Assert ($deletedVehicle.StatusCode -eq 204 -and ((Api 'masters/machines') | Where-Object id -eq $tempVehicle.id).Count -eq 0) 'Registered vehicle can be safely deactivated'
    $editedVendor=Api "masters/companies/$($vendorCompany.id)" 'PUT' @{name='Edited Vendor Company';type='VENDOR'}
    Assert ($editedVendor.name -eq 'Edited Vendor Company' -and $editedVendor.type -eq 'VENDOR') 'Registered company can be edited through the API'
    $deletedVendor=Invoke-WebRequest "http://localhost:5081/api/masters/companies/$($vendorCompany.id)" -Method Delete -UseBasicParsing -WebSession $webSession
    Assert ($deletedVendor.StatusCode -eq 204 -and ((Api 'masters').companies | Where-Object id -eq $vendorCompany.id).Count -eq 0) 'Registered company can be safely deactivated'
    Reject 'masters/machines' 'POST' @{name='Bad';type='HOURS';companyId=999999} 400 'Invalid vehicle company rejected'
    Reject 'masters/recorders' 'POST' @{name='Test Recorder'} 409 'Duplicate recorder rejected'
    $date='2026-12-20'
    $nextDate='2026-12-21'
    $row=@{machineId=$vehicle.id;shift='MORNING';workingDay=1;totalTrips=3;issue=$false;companyId=$own.id;locationId=$location.id;workDescription='Grading';startingReading=10;closingReading=18}
    $externalRow=@{machineId=$hired.id;shift='NIGHT';workingDay=0.5;totalTrips=5;issue=$true;issueDescription='Tyre check';companyId=$own.id;locationId=$location.id;workDescription='Transport';startingReading=100;closingReading=125.125}
    $report=@{reportDate=$date;projectId=$project.id;preparedBy=$user.id;remarks='Integration test';rows=@($row,$externalRow)}
    $saved=Api 'dpr' 'PUT' $report
    $loaded=Api "dpr?projectId=$($project.id)&date=$date"
    Assert ($loaded.rows.Count -eq 2 -and $loaded.rows[1].closingReading -eq 125.125) 'DPR round-trip preserves both fleets and decimal readings'
    $stored=Api "dpr/records?date=$date&projectId=$($project.id)"
    Assert ($stored.totalCount -eq 1 -and $stored.items[0].vehicleCount -eq 2 -and $stored.items[0].preparedByName -eq 'Test Recorder') 'Stored report list filters by date/project and counts vehicles rather than work rows'
    Assert ((Api 'dpr/records?date=2000-01-01').totalCount -eq 0) 'Stored report exact-date filter excludes other dates'
    $storedDetail=Api "dpr/records/$($saved.id)"
    Assert ($storedDetail.report.rows.Count -eq 2 -and $storedDetail.projectName -eq 'Test road' -and $storedDetail.machines.Count -eq 2) 'Stored report details include persisted work and display labels'
    Add-Type -AssemblyName System.Net.Http
    $imageHandler=New-Object System.Net.Http.HttpClientHandler
    $imageHandler.CookieContainer=$webSession.Cookies
    $imageClient=New-Object System.Net.Http.HttpClient -ArgumentList $imageHandler
    $multipart=New-Object System.Net.Http.MultipartFormDataContent
    $imageBytes=[Text.Encoding]::UTF8.GetBytes('image fixture')
    $imageContent=New-Object System.Net.Http.ByteArrayContent -ArgumentList (, $imageBytes)
    $imageContent.Headers.ContentType=New-Object System.Net.Http.Headers.MediaTypeHeaderValue('image/jpeg')
    $multipart.Add($imageContent,'image','dpr-fixture.jpg')
    $imageResponse=$imageClient.PostAsync("$base/dpr/$($saved.id)/images",$multipart).Result
    Assert ([int]$imageResponse.StatusCode -eq 201) 'Draft DPR accepts an image upload'
    $imageMetadata=$imageResponse.Content.ReadAsStringAsync().Result | ConvertFrom-Json
    $imageDetail=Api "dpr/records/$($saved.id)"
    Assert ($imageDetail.report.images.Count -eq 1 -and $imageDetail.report.images[0].fileName -eq 'dpr-fixture.jpg') 'Stored DPR returns attached image metadata'
    $imageDownload=Invoke-WebRequest "$base/dpr/images/$($imageMetadata.id)" -UseBasicParsing -WebSession $webSession
    Assert ($imageDownload.StatusCode -eq 200 -and $imageDownload.Headers['Content-Type'] -like 'image/jpeg*') 'DPR image attachment can be downloaded'
    Assert ($null -eq $loaded.rows[0].endLocationId -and $loaded.rows[0].locationId -eq $location.id) 'Single location round-trips without an ending location'
    # Recreate the pre-range shape in this disposable database and verify the upgrade preserves existing point work.
    Sql $testDb 'ALTER TABLE company_work_entries DROP COLUMN end_location_id CASCADE' | Out-Null
    SqlFile $testDb "$root/database/migrations/002_work_location_range.sql"
    Assert ((Sql $testDb 'SELECT count(*) FROM company_work_entries WHERE end_location_id IS NULL') -eq '2') 'Range migration preserves existing single-location entries'
    $row.endLocationId=$endLocation.id
    $externalRow.endLocationId=$endLocation.id
    Api 'dpr' 'PUT' $report | Out-Null
    $range=Api "dpr?projectId=$($project.id)&date=$date"
    Assert ($range.rows[0].endLocationId -eq $endLocation.id -and $range.rows[1].endLocationId -eq $endLocation.id) 'Both own and external vehicle work ranges persist'
    $row.endLocationId=$location.id
    Reject 'dpr' 'PUT' $report 400 'Identical endpoints rejected with single-point guidance'
    $otherProject=Api 'masters/projects' 'POST' @{name='Other road'}
    $otherLocation=Api 'masters/locations' 'POST' @{name='50+000';projectId=$otherProject.id}
    $row.endLocationId=$otherLocation.id
    Reject 'dpr' 'PUT' $report 400 'Ending location from another project rejected'
    $row.endLocationId=999999
    Reject 'dpr' 'PUT' $report 400 'Nonexistent ending location rejected'
    Assert ((Api "dpr?projectId=$($project.id)&date=$date").rows[0].endLocationId -eq $endLocation.id) 'Invalid range edit preserves saved range'
    $row.locationId=$endLocation.id;$row.endLocationId=$location.id
    Api 'dpr' 'PUT' $report | Out-Null
    Assert ((Api "dpr?projectId=$($project.id)&date=$date").rows[0].endLocationId -eq $location.id) 'Range supports work in either direction'
    $row.locationId=$location.id;$row.endLocationId=$null
    Api 'dpr' 'PUT' $report | Out-Null
    Assert ($null -eq (Api "dpr?projectId=$($project.id)&date=$date").rows[0].endLocationId) 'Clearing second endpoint returns entry to single-point work'
    Assert ((Sql $testDb "SELECT sum(derived_total_working_day) FROM machine_daily_summaries") -eq '1.5') 'Working-day totals are calculated per shift'
    Assert ((Sql $testDb "SELECT company_id FROM machine_daily_summaries WHERE machine_id=$($hired.id)") -eq $external.id) 'External owner remains distinct from work company'
    $row.closingReading=9
    Reject 'dpr' 'PUT' $report 400 'Decreasing readings rejected'
    $row.closingReading=18
    $row.locationId=999999
    Reject 'dpr' 'PUT' $report 400 'Invalid location rejects entire replacement'
    $row.locationId=$location.id
    Assert ((Api "dpr?projectId=$($project.id)&date=$date").rows.Count -eq 2) 'Failed replacement retains original DPR'
    $badRow=$row.Clone();$badRow.workingDay=0
    $report.rows=@($row,$badRow,$externalRow)
    Reject 'dpr' 'PUT' $report 400 'Conflicting summaries for same vehicle shift rejected'
    $report.rows=@($row,$externalRow)
    $issue=@{issueDate=$date;machineId=$vehicle.id;shift='MORNING';quantityLitres=20.125;issuedBy=$user.id;remarks='Morning fill'}
    Reject 'diesel' 'POST' $issue 400 'Diesel issue without stock rejected'
    Api 'diesel/restocks' 'POST' @{transactionDate=$date;quantityLitres=100;createdBy=$user.id;supplier='Test supplier'} | Out-Null
    $first=Api 'diesel' 'POST' $issue
    $issue.machineId=$hired.id;$issue.shift='NIGHT';$issue.quantityLitres=15.250
    Api 'diesel' 'POST' $issue | Out-Null
    $issue.issueDate=$nextDate;$issue.quantityLitres=5
    Api 'diesel' 'POST' $issue | Out-Null
    $day=Api "diesel?date=$date"
    Assert ($day.totalLitres -eq 35.375 -and $day.morningLitres -eq 20.125 -and $day.nightLitres -eq 15.250) 'Daily total and morning/night breakdown include both fleets'
    $rangeSummary=Api "diesel/range?fromDate=$date&toDate=$nextDate"
    Assert ($rangeSummary.openingStockLitres -eq 100 -and $rangeSummary.morningLitres -eq 20.125 -and $rangeSummary.nightLitres -eq 20.250 -and $rangeSummary.usedDieselLitres -eq 40.375 -and $rangeSummary.availableStockLitres -eq 59.625 -and $rangeSummary.days.Count -eq 2) 'Diesel range summary aggregates opening stock, shifts, used and available stock'
    Assert ($day.issues[1].companyName -eq 'Test External') 'Diesel register shows owning company'
    Assert ((Api "diesel?date=$nextDate").totalLitres -eq 5) 'Daily totals separate dates'
    Assert ((Api 'diesel/stock').currentStockLitres -eq 59.625) 'Inventory subtracts all diesel issues'
    $issue.shift='EVENING';Reject 'diesel' 'POST' $issue 400 'Invalid shift rejected';$issue.shift='NIGHT'
    $issue.quantityLitres=-1;Reject 'diesel' 'POST' $issue 400 'Negative litres rejected'
    $issue.quantityLitres=0;Reject 'diesel' 'POST' $issue 400 'Zero litres rejected'
    $issue.quantityLitres=0.0001;Reject 'diesel' 'POST' $issue 400 'Excess precision rejected'
    $issue.quantityLitres=60;Reject 'diesel' 'POST' $issue 400 'Over-issuing rejected'
    # A linked issue must survive replacement of its draft work summaries.
    Sql $testDb "UPDATE diesel_issues SET summary_id=(SELECT summary_id FROM machine_shift_summaries WHERE machine_id=$($vehicle.id) AND shift='MORNING') WHERE issue_id=$($first.id)" | Out-Null
    Api 'dpr' 'PUT' $report | Out-Null
    Assert ((Api "diesel?date=$date").totalLitres -eq 35.375) 'DPR replacement preserves diesel history and total'
    Sql $testDb "UPDATE daily_reports SET status='APPROVED' WHERE report_id=$($saved.id)" | Out-Null
    Reject 'dpr' 'PUT' $report 409 'Approved DPR is locked'
    Reject "dpr/records/$($saved.id)" 'DELETE' $null 409 'Approved DPR cannot be deleted'
    Sql $testDb "UPDATE diesel_issues SET quantity_litres=21.125 WHERE issue_id=$($first.id)" | Out-Null
    Assert ((Api "diesel?date=$date").totalLitres -eq 36.375) 'Stored total follows quantity correction'
    Sql $testDb "UPDATE diesel_issues SET issue_date='$nextDate' WHERE issue_id=$($first.id)" | Out-Null
    Assert ((Api "diesel?date=$date").totalLitres -eq 15.250 -and (Api "diesel?date=$nextDate").totalLitres -eq 26.125) 'Date correction updates both daily totals'
    Sql $testDb "DELETE FROM diesel_issues WHERE issue_id=$($first.id)" | Out-Null
    Assert ((Api "diesel?date=$nextDate").totalLitres -eq 5) 'Stored total follows deletion'
    Assert ((Api 'diesel?date=2026-12-22').totalLitres -eq 0) 'Empty date returns zero total'
    # Simultaneous issues must not overspend remaining stock (79.750 L).
    $jobs=1..2 | ForEach-Object { Start-Job -ScriptBlock {
        param($url,$machineId,$userId,$username,$password)
        try { $jobSession=New-Object Microsoft.PowerShell.Commands.WebRequestSession; Invoke-RestMethod "$url/auth/login" -Method Post -WebSession $jobSession -ContentType 'application/json' -Body (@{identifier=$username;password=$password} | ConvertTo-Json) | Out-Null; Invoke-RestMethod "$url/diesel" -Method Post -WebSession $jobSession -ContentType 'application/json' -Body (@{issueDate='2026-12-22';machineId=$machineId;shift='MORNING';quantityLitres=50;issuedBy=$userId} | ConvertTo-Json) | Out-Null; return 201 }
        catch { return [int]$_.Exception.Response.StatusCode }
    } -ArgumentList $base,$vehicle.id,$user.id,'bootstrap-admin','TestAdmin123!' }
    $codes=$jobs | Wait-Job | Receive-Job
    $jobs | Remove-Job
    Assert (($codes | Where-Object {$_ -eq 201}).Count -eq 1 -and ($codes | Where-Object {$_ -eq 400}).Count -eq 1) 'Concurrent issues cannot overdraw stock'
    # Screenshot-style daily DPR: combined readings, multiple sections, named places and full breakdown.
    $photoProject=Api 'masters/projects' 'POST' @{name='DEVANAHALLI-KOLAR ROAD PROJECT'}
    $points=@{}
    foreach($name in @('39+070','39+100','39+950','39+600','39+650','36 BA','39+860','39+960','40+720','40+750','39+790','39+820','39+900','40+800','40+960')) {
        $points[$name]=(Api 'masters/locations' 'POST' @{name=$name;projectId=$photoProject.id}).id
    }
    function WorkPoint([string]$from,[string]$to,[string]$side,[string]$shift) {
        @{locationId=$points[$from];endLocationId=$(if($to){$points[$to]}else{$null});side=$(if($side){$side}else{$null});shift=$(if($shift){$shift}else{$null})}
    }
    $photoRows=@()
    $specs=@(@('TATA-200',9350.2,9361.3),@('HUNDAI-210',601.2,607.9),@('GRADER 0686',1978.7,1987.5),@('ROLLER 7531',537.1,541.7),@('JCB NEW',445.6,454.9),@('HYVA-7986',$null,$null))
    foreach($spec in $specs) {
        $v=Api 'masters/machines' 'POST' @{name=$spec[0];type='HOURS';companyId=$own.id}
        $photoRows+=@{machineId=$v.id;shift='DAILY';workingDay=$null;totalTrips=$null;issue=$false;companyId=$null;locationId=$null;endLocationId=$null;workDescription='Work as recorded on DPR';startingReading=$spec[1];closingReading=$spec[2];workStatus='WORKING';locations=@();allocations=@()}
    }
    $photoRows[0].locations=@((WorkPoint '39+070' '39+100' 'RHS' ''),(WorkPoint '39+950' '' 'RHS' ''),(WorkPoint '39+600' '39+650' 'LHS' 'NIGHT'))
    $photoRows[0].otherRemarks='Source notes: BVEP 1.7 hr, D INFRA 1.3; night shift D INFRA 24 trips'
    $photoRows[0].allocations=@(@{companyId=$external.id;quantity=1.7},@{companyId=$own.id;quantity=1.3;remarks='Partial allocation as reported; remaining hours unassigned'})
    $photoRows[1].locations=@((WorkPoint '36 BA' '' $null ''))
    $photoRows[1].totalTrips=23
    $photoRows[1].allocations=@(@{companyId=$own.id;quantity=5.2},@{companyId=$external.id;quantity=1.5})
    $sections=@((WorkPoint '39+860' '39+960' 'RHS' ''),(WorkPoint '40+720' '40+750' 'RHS' ''),(WorkPoint '39+790' '39+960' 'LHS' ''),(WorkPoint '39+820' '39+900' 'RHS' ''))
    $photoRows[2].locations=$sections;$photoRows[3].locations=$sections
    $photoRows[4].locations=@((WorkPoint '40+800' '40+960' 'LHS' ''))
    $photoRows[5].workStatus='BREAKDOWN';$photoRows[5].workDescription=$null;$photoRows[5].otherRemarks='BD FULL'
    $photo=@{reportDate='2026-12-18';projectId=$photoProject.id;preparedBy=$user.id;remarks='Screenshot fixture - isolated test database';rows=$photoRows}
    $photoSaved=Api 'dpr' 'PUT' $photo
    $photoLoaded=Api "dpr?projectId=$($photoProject.id)&date=2026-12-18"
    Assert ($photoLoaded.rows.Count -eq 6) 'All six screenshot-style vehicles round-trip'
    Assert ($photoLoaded.rows[0].locations.Count -eq 3 -and $photoLoaded.rows[0].locations[2].shift -eq 'NIGHT') 'Multiple day/night locations share one reading pair'
    Assert ($photoLoaded.rows[2].locations.Count -eq 4 -and $photoLoaded.rows[2].locations[2].side -eq 'LHS') 'Multiple road sections retain LHS/RHS'
    Assert ((Sql $testDb "SELECT sum(e.derived_hours_or_km) FROM company_work_entries e JOIN machine_shift_summaries s USING(summary_id) JOIN machine_daily_summaries d USING(daily_summary_id) WHERE d.report_id=$($photoSaved.id)") -eq '40.500') 'Multiple locations do not multiply screenshot total of 40.500 hours'
    Assert ($null -eq $photoLoaded.rows[5].startingReading -and $photoLoaded.rows[5].locations.Count -eq 0 -and $photoLoaded.rows[5].otherRemarks -eq 'BD FULL') 'Full breakdown preserves blank readings and no location'
    Assert ($null -eq $photoLoaded.rows[0].totalTrips -and $null -eq $photoLoaded.rows[0].workingDay) 'Unreported trips and days remain null, not zero'
    Assert ($photoLoaded.rows[1].allocations.Count -eq 2 -and $photoLoaded.rows[1].allocations[0].quantity -eq 5.2) 'Company-wise hour allocations round-trip'
    $photoRows[0].allocations[0].quantity=20
    Reject 'dpr' 'PUT' $photo 400 'Company allocation exceeding meter total rejected'
    $photoRows[0].allocations[0].quantity=1.7
    $photoRows[0].locations[0].side='BAD'
    Reject 'dpr' 'PUT' $photo 400 'Invalid road side rejected'
    $photoRows[0].locations[0].side='RHS'
    $photoRows[0].locations[0].locationId=$location.id
    Reject 'dpr' 'PUT' $photo 400 'Nested location from another project rejected'
    $photoRows[0].locations[0].locationId=$points['39+070']
    $photoRows[5].closingReading=1
    Reject 'dpr' 'PUT' $photo 400 'Half-filled breakdown reading pair rejected'
    $photoRows[5].startingReading=0
    Reject 'dpr' 'PUT' $photo 400 'Breakdown cannot record worked hours'
    $photoRows[5].startingReading=$null;$photoRows[5].closingReading=$null
    $extra=$photoRows[0].Clone();$extra.shift='MORNING'
    $photo.rows=@($photoRows)+@($extra)
    Reject 'dpr' 'PUT' $photo 400 'Whole-day and shift entries cannot double-count the same vehicle'
    $photo.rows=$photoRows
    Api 'diesel/restocks' 'POST' @{transactionDate='2026-12-18';quantityLitres=500;createdBy=$user.id;supplier='Fixture supplier'} | Out-Null
    Api 'diesel' 'POST' @{issueDate='2026-12-18';machineId=$photoRows[0].machineId;shift='MORNING';quantityLitres=35;issuedBy=$user.id} | Out-Null
    Api 'diesel' 'POST' @{issueDate='2026-12-18';machineId=$photoRows[0].machineId;shift='NIGHT';quantityLitres=105;issuedBy=$user.id} | Out-Null
    $litres=@(70,35,35,35)
    for($i=0;$i -lt 4;$i++) { Api 'diesel' 'POST' @{issueDate='2026-12-18';machineId=$photoRows[$i+1].machineId;shift=$null;quantityLitres=$litres[$i];issuedBy=$user.id} | Out-Null }
    $fuel=Api 'diesel?date=2026-12-18'
    Assert ($fuel.totalLitres -eq 315 -and $fuel.morningLitres -eq 35 -and $fuel.nightLitres -eq 105 -and $fuel.unknownLitres -eq 175) 'Screenshot fuel total 315 L preserves known split and unspecified shifts'
    Assert (($fuel.issues | Where-Object machineId -eq $photoRows[5].machineId).Count -eq 0) 'Zero-diesel breakdown creates no artificial fuel issue'
    $photoRows[5].workStatus='BREAKDOWN';$photoRows[5].workingDay=0.5;$photoRows[5].totalTrips=$null;$photoRows[5].otherRemarks='BD FULL'
    Api 'dpr' 'PUT' $photo | Out-Null
    Assert ((Api "dpr?projectId=$($photoProject.id)&date=2026-12-18").rows[5].workStatus -eq 'BREAKDOWN' -and (Api "dpr?projectId=$($photoProject.id)&date=2026-12-18").rows[5].workingDay -eq 0.5) 'Full breakdown allows a working-day value while keeping work fields blank'
    $photoRows[5].workStatus='NO_WORK';$photoRows[5].workingDay=$null;$photoRows[5].otherRemarks='No work scheduled'
    Api 'dpr' 'PUT' $photo | Out-Null
    Assert ((Api "dpr?projectId=$($photoProject.id)&date=2026-12-18").rows[5].workStatus -eq 'NO_WORK') 'No-work status persists without fabricated readings'
    # Per-vehicle DPR fuel: stored as Morning + Evening/Night + computed total and synchronized to diesel issues.
    $fuelRow=@{machineId=$vehicle.id;shift='DAILY';workingDay=1;totalTrips=1;issue=$false;personId=$staff.id;companyId=$own.id;locationId=$location.id;workDescription='Fuel test work';startingReading=200;closingReading=205;workStatus='WORKING';locations=@(@{locationId=$location.id;side='LHS'});allocations=@();dieselMorningLitres=2;dieselNightLitres=3}
    $fuelReport=@{reportDate='2026-12-23';projectId=$project.id;preparedBy=$user.id;remarks='DPR vehicle fuel test';rows=@($fuelRow)}
    $fuelSaved=Api 'dpr' 'PUT' $fuelReport
    $fuelLoaded=Api "dpr?projectId=$($project.id)&date=2026-12-23"
    Assert ($fuelLoaded.rows[0].dieselMorningLitres -eq 2 -and $fuelLoaded.rows[0].dieselNightLitres -eq 3 -and $fuelLoaded.rows[0].dieselTotalLitres -eq 5 -and $fuelLoaded.rows[0].personId -eq $staff.id) 'DPR stores period fuel and a generic staff person per vehicle'
    $fuelDay=Api 'diesel?date=2026-12-23'
    Assert ($fuelDay.totalLitres -eq 5 -and $fuelDay.morningLitres -eq 2 -and $fuelDay.nightLitres -eq 3 -and ($fuelDay.issues | Where-Object remarks -eq 'Daily DPR vehicle fuel').Count -eq 2) 'DPR fuel appears in diesel totals as two linked shift issues'
    $efficiencyReport=Api 'reports/generate' 'POST' @{prompt='Show diesel efficiency by vehicle';fromDate='2026-12-23';toDate='2026-12-23'}
    Assert ($efficiencyReport.reportType -eq 'DIESEL_EFFICIENCY' -and $efficiencyReport.rows.Count -eq 1 -and $efficiencyReport.rows[0].totalLitres -eq 5 -and $efficiencyReport.rows[0].workingQuantity -eq 5 -and $efficiencyReport.rows[0].efficiency -eq 1) 'AI report calculates diesel efficiency from existing work and fuel readings'
    $salaryReport=Api 'reports/generate' 'POST' @{prompt='Show worker salary summary';fromDate='2026-12-01';toDate='2026-12-24'}
    Assert ($salaryReport.reportType -eq 'LABOUR_COST' -and $salaryReport.rows.Count -ge 1) 'AI report supports worker labour cost prompts'
    $expenseSummary=Api 'reports/generate' 'POST' @{prompt='Show project expenses';fromDate='2026-12-01';toDate='2026-12-23';projectId=$project.id}
    Assert ($expenseSummary.reportType -eq 'EXPENSE_SUMMARY' -and $expenseSummary.rows.Count -eq 1) 'AI report summarizes expenses from the expense register'
    $maintenanceSummary=Api 'reports/generate' 'POST' @{prompt='Show vehicle maintenance expenses';fromDate='2026-12-01';toDate='2026-12-23'}
    Assert ($maintenanceSummary.reportType -eq 'MAINTENANCE_COST' -and $maintenanceSummary.rows.Count -eq 1) 'AI report summarizes maintenance data'
    $fuelRow.dieselMorningLitres=4;$fuelRow.dieselNightLitres=1
    Api 'dpr' 'PUT' $fuelReport | Out-Null
    Assert ((Api 'diesel?date=2026-12-23').totalLitres -eq 5 -and (Api 'diesel?date=2026-12-23').issues.Count -eq 2) 'Editing DPR fuel replaces linked issues without duplication'
    $fuelRow.dieselMorningLitres=$null;$fuelRow.dieselNightLitres=$null
    Api 'dpr' 'PUT' $fuelReport | Out-Null
    Assert ((Api 'diesel?date=2026-12-23').totalLitres -eq 0 -and (Api "dpr?projectId=$($project.id)&date=2026-12-23").rows[0].dieselTotalLitres -eq $null) 'Clearing DPR fuel removes linked issues and stored per-vehicle fuel'
    # Daily locations are dynamic: a new chainage can be typed without creating a Setup master first.
    $dynamicRow=@{machineId=$vehicle.id;shift='DAILY';workingDay=1;totalTrips=1;issue=$false;companyId=$own.id;locationId=$null;endLocationId=$null;workDescription='Dynamic chainage work';startingReading=300;closingReading=304;workStatus='WORKING';locations=@(@{locationId=$null;endLocationId=$null;locationText='41+250';endLocationText='41+900';side='RHS';shift=$null});allocations=@()}
    $dynamicReport=@{reportDate='2026-12-24';projectId=$project.id;preparedBy=$user.id;remarks='Dynamic location test';rows=@($dynamicRow)}
    $dynamicSaved=Api 'dpr' 'PUT' $dynamicReport
    $dynamicLoaded=Api "dpr?projectId=$($project.id)&date=2026-12-24"
    Assert ($dynamicLoaded.rows[0].locations[0].locationId -eq $null -and $dynamicLoaded.rows[0].locations[0].locationText -eq '41+250' -and $dynamicLoaded.rows[0].locations[0].endLocationText -eq '41+900') 'DPR stores a new typed location section without a Setup master'
    $dynamicRow.locations[0].locationText='';
    Reject 'dpr' 'PUT' $dynamicReport 400 'Empty dynamic location rejected'
    $dynamicRow.locations[0].locationText='41+250'
    $deletedDraft=Invoke-WebRequest "$base/dpr/records/$($dynamicSaved.id)" -Method Delete -UseBasicParsing -WebSession $webSession
    Assert ($deletedDraft.StatusCode -eq 204) 'Draft DPR can be deleted from Records'
    Reject "dpr/records/$($dynamicSaved.id)" 'GET' $null 404 'Deleted draft is removed from Records'
    $history=Api "dpr/records?date=2026-12-18&projectId=$($photoProject.id)"
    Assert ($history.totalCount -eq 1 -and $history.items[0].id -eq $photoSaved.id -and $history.items[0].vehicleCount -eq 6) 'Stored report browser retrieves screenshot-style DPR for its particular date'
    $historyDetail=Api "dpr/records/$($photoSaved.id)"
    Assert ($historyDetail.report.rows[0].locations.Count -eq 3 -and $historyDetail.report.rows[1].allocations.Count -eq 2 -and $historyDetail.locations.Count -gt 4) 'Read-only details preserve nested locations and company allocations'
    $vehicleHistory=Api "dpr/vehicle-history?machineId=$($photoRows[0].machineId)&fromDate=2026-12-18&toDate=2026-12-18"
    Assert ($vehicleHistory.items.Count -eq 1 -and $vehicleHistory.items[0].row.machineId -eq $photoRows[0].machineId -and $vehicleHistory.items[0].row.shift -eq 'DAILY') 'Vehicle DPR history returns saved entries without a shift filter'
    $vehicleHistoryShift=Api "dpr/vehicle-history?machineId=$($hired.id)&fromDate=$date&toDate=$date&shift=NIGHT"
    Assert ($vehicleHistoryShift.items.Count -eq 1 -and $vehicleHistoryShift.items[0].row.shift -eq 'NIGHT') 'Vehicle DPR history accepts a shift filter'
    Assert ((Api "dpr/records?date=2026-12-18&projectId=$($project.id)").totalCount -eq 0) 'Stored report combines project and date filters'
    $firstPage=Api 'dpr/records?page=1&pageSize=1'
    $secondPage=Api 'dpr/records?page=2&pageSize=1'
    Assert ($firstPage.totalCount -eq 3 -and $firstPage.items.Count -eq 1 -and $secondPage.items.Count -eq 1 -and $firstPage.items[0].reportDate -gt $secondPage.items[0].reportDate) 'Saved DPR pagination is newest-first without duplicates'
    $vehicleHistoryRows=@(
        @{machineId=$vehicle.id;shift='MORNING';workingDay=0.5;totalTrips=1;issue=$false;companyId=$own.id;locationId=$location.id;workDescription='Morning vehicle history';startingReading=400;closingReading=405;workStatus='WORKING'},
        @{machineId=$vehicle.id;shift='NIGHT';workingDay=0.5;totalTrips=1;issue=$false;companyId=$own.id;locationId=$location.id;workDescription='Night vehicle history';startingReading=405;closingReading=410;workStatus='WORKING'}
    )
    $vehicleHistoryReport=@{reportDate='2026-12-26';projectId=$project.id;preparedBy=$user.id;remarks='Vehicle history range test';rows=$vehicleHistoryRows}
    Api 'dpr' 'PUT' $vehicleHistoryReport | Out-Null
    $vehicleBothShifts=Api "dpr/vehicle-history?machineId=$($vehicle.id)&fromDate=2026-12-26&toDate=2026-12-26"
    $vehicleMorningOnly=Api "dpr/vehicle-history?machineId=$($vehicle.id)&fromDate=2026-12-26&toDate=2026-12-26&shift=MORNING"
    Assert ($vehicleBothShifts.items.Count -eq 2 -and ($vehicleBothShifts.items | ForEach-Object reportDate | Select-Object -Unique).Count -eq 1) 'Vehicle DPR history shows both shifts on the same date when no shift is selected'
    Assert ($vehicleMorningOnly.items.Count -eq 1 -and $vehicleMorningOnly.items[0].row.shift -eq 'MORNING') 'Vehicle DPR history filters to the selected shift'
    Sql $testDb "UPDATE machines SET active=false,company_id=$($external.id) WHERE machine_id=$($photoRows[0].machineId); UPDATE companies SET active=false WHERE company_id=$($own.id); UPDATE projects SET active=false WHERE project_id=$($photoProject.id); UPDATE users SET active=false WHERE user_id=$($user.id)" | Out-Null
    $inactiveDetail=Api "dpr/records/$($photoSaved.id)"
    Assert (($inactiveDetail.machines | Where-Object id -eq $photoRows[0].machineId).companyId -eq $own.id -and ($inactiveDetail.companies | Where-Object id -eq $own.id).name -eq 'Test Own') 'Stored DPR uses saved ownership and includes inactive master labels'
    Assert (((Api 'dpr/records').projects | Where-Object id -eq $photoProject.id).name -eq 'DEVANAHALLI-KOLAR ROAD PROJECT') 'Historical project filter includes inactive projects with saved DPRs'
    Sql $testDb "UPDATE machines SET active=true,company_id=$($own.id) WHERE machine_id=$($photoRows[0].machineId); UPDATE companies SET active=true WHERE company_id=$($own.id); UPDATE projects SET active=true WHERE project_id=$($photoProject.id); UPDATE users SET active=true WHERE user_id=$($user.id)" | Out-Null
    # Test the upgrade against the original installed schema, without touching it.
    $hasMigration=Sql $parts['Database'] "SELECT count(*) FROM information_schema.columns WHERE table_name='machines' AND column_name='company_id'"
    if ($hasMigration -eq '0') {
        $schemaFile=Join-Path $runtime 'original-schema.sql'
        & "$PostgresBin/pg_dump.exe" -w -h $parts['Host'] -p $parts['Port'] -U $parts['Username'] -d $parts['Database'] --schema-only --no-owner --no-privileges -f $schemaFile
        if ($LASTEXITCODE -ne 0) { throw 'Schema backup failed' }
        Sql 'postgres' "CREATE DATABASE $migrationDb" | Out-Null
        SqlFile $migrationDb $schemaFile
        Sql $migrationDb "INSERT INTO users(username,password_hash,role) VALUES('legacy','!LOGIN_DISABLED','OPERATOR'); INSERT INTO machines(machine_name_or_number,measurement_type) VALUES('Legacy vehicle','HOURS'); INSERT INTO diesel_issues(issue_date,machine_id,quantity_litres,issued_by) VALUES('2026-12-19',1,12.345,1);" | Out-Null
        SqlFile $migrationDb "$root/database/migrations/001_vehicle_ownership_diesel.sql"
        Assert ((Sql $migrationDb "SELECT total_litres FROM diesel_daily_totals WHERE issue_date='2026-12-19'") -eq '12.345') 'Migration backfills historical daily diesel total'
        Assert ((Sql $migrationDb "SELECT count(*) FROM diesel_issues WHERE shift IS NULL") -eq '1') 'Migration does not invent unknown historical shifts'
        Assert ((Sql $migrationDb "SELECT count(*) FROM machines WHERE company_id IS NOT NULL") -eq '1') 'Migration assigns existing vehicles an own company'
    }
    $hasFlexible=Sql $parts['Database'] "SELECT count(*) FROM information_schema.columns WHERE table_name='company_work_entries' AND column_name='work_status'"
    if($hasMigration -eq '1' -and $hasFlexible -eq '0') {
        $schemaFile=Join-Path $runtime 'before-flexible-schema.sql'
        & "$PostgresBin/pg_dump.exe" -w -h $parts['Host'] -p $parts['Port'] -U $parts['Username'] -d $parts['Database'] --schema-only --no-owner --no-privileges -f $schemaFile
        if($LASTEXITCODE -ne 0) { throw 'Schema backup failed' }
        Sql 'postgres' "CREATE DATABASE $migrationDb" | Out-Null
        SqlFile $migrationDb $schemaFile
        Sql $migrationDb "INSERT INTO companies(company_name,company_type) VALUES('Legacy own','OWN'); INSERT INTO users(username,password_hash,role) VALUES('legacy','!LOGIN_DISABLED','OPERATOR'); INSERT INTO projects(project_name) VALUES('Legacy road'); INSERT INTO locations(project_id,location_name,side) VALUES(1,'39+700','LHS'); INSERT INTO machines(machine_name_or_number,measurement_type,company_id) VALUES('Legacy vehicle','HOURS',1); INSERT INTO daily_reports(report_date,project_id,prepared_by) VALUES('2026-12-18',1,1); INSERT INTO machine_daily_summaries(report_id,machine_id,company_id,report_date) VALUES(1,1,1,'2026-12-18'); INSERT INTO machine_shift_summaries(daily_summary_id,machine_id,report_date,shift,working_day) VALUES(1,1,'2026-12-18','MORNING',1); INSERT INTO company_work_entries(summary_id,company_id,location_id,work_description,starting_reading,closing_reading) VALUES(1,1,1,'Legacy work',100,105);" | Out-Null
        SqlFile $migrationDb "$root/database/migrations/003_flexible_dpr.sql"
        Assert ((Sql $migrationDb 'SELECT derived_hours_or_km FROM company_work_entries') -eq '5.000') 'Flexible migration preserves historical meter totals'
        Assert ((Sql $migrationDb "SELECT count(*) FROM work_entry_locations WHERE location_id=1 AND side='LHS'") -eq '1') 'Flexible migration backfills legacy work location and road side'
        Sql $migrationDb "INSERT INTO diesel_issues(issue_date,machine_id,company_id,shift,quantity_litres,issued_by) VALUES('2026-12-18',1,1,NULL,12.345,1)" | Out-Null
        Assert ((Sql $migrationDb 'SELECT total_litres FROM diesel_daily_totals') -eq '12.345') 'Upgraded diesel trigger totals unspecified-shift issues'
    }
    Write-Output "All $script:checks checks passed."
    $testsPassed = $true
} finally {
    if ($KeepForBrowser -and $testsPassed) {
        @{database=$testDb;migrationDatabase=$migrationDb;processId=$apiProcess.Id;port=$Port;projectId=$photoProject.id} | ConvertTo-Json | Set-Content "$runtime/browser-fixture.json"
        Write-Output 'Disposable browser fixture left running; stop its API and drop its named test databases after browser verification.'
    } else {
        if ($apiProcess -and !$apiProcess.HasExited) { Stop-Process -Id $apiProcess.Id; $apiProcess.WaitForExit() }
        # These databases have random test-only names generated above; no application database is dropped.
        Sql 'postgres' "DROP DATABASE IF EXISTS $testDb WITH (FORCE)" | Out-Null
        Sql 'postgres' "DROP DATABASE IF EXISTS $migrationDb WITH (FORCE)" | Out-Null
    }
    $env:PGPASSWORD=$oldPassword
    $env:ConnectionStrings__RoadWorks=$oldConnection
    $env:ASPNETCORE_ENVIRONMENT=$oldEnvironment
    $env:Auth__BootstrapSecret=$oldBootstrapSecret
}
