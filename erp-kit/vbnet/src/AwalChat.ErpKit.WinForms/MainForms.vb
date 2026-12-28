Imports System.Collections.Generic
Imports System.Linq
Imports AwalChat.ErpKit

Namespace AwalChat.ErpKit.WinForms

    ''' <summary>Entry screen: the kit's pages.</summary>
    Public Class MainForm
        Inherits Form

        Public Sub New()
            Ui.Prepare(Me, "أول شات — إرسال القوالب", 460, 330)
            Me.StartPosition = FormStartPosition.CenterScreen
            Dim panel As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown, .Padding = New Padding(16), .WrapContents = False}
            panel.Controls.Add(Ui.Label("ربط النظام بأول شات لإرسال قوالب واتساب", True))
            Dim add = Sub(text As String, open As Func(Of Form))
                          Dim b = Ui.Button(text, Sub() open().ShowDialog(Me))
                          b.Width = 400
                          b.AutoSize = False
                          b.Height = 36
                          panel.Controls.Add(b)
                      End Sub
            add("الاتصال بأول شات (المفتاح)", Function() New ConnectionForm())
            add("إعدادات الإرسال (قالب لكل عملية)", Function() New SettingsListForm())
            add("الحقول المخصصة", Function() New CustomFieldsForm())
            add("سجل الإرسال", Function() New SendLogForm())
            add("تجربة: إرسال مستند", Function() New DemoSendForm())
            Controls.Add(panel)
        End Sub
    End Class

    ''' <summary>API key (awk_...) or workspace HMAC key, from AwalChat: Settings > Data &amp; developers > API keys.</summary>
    Public Class ConnectionForm
        Inherits Form

        Private ReadOnly _baseUrl As TextBox = Ui.TextBox(360)
        Private ReadOnly _mode As ComboBox = Ui.Combo()
        Private ReadOnly _apiKey As TextBox = Ui.TextBox(360)
        Private ReadOnly _domain As TextBox = Ui.TextBox(360)
        Private ReadOnly _clientId As TextBox = Ui.TextBox(360)
        Private ReadOnly _secret As TextBox = Ui.TextBox(360)

        Public Sub New()
            Ui.Prepare(Me, "الاتصال بأول شات", 600, 330)
            _apiKey.UseSystemPasswordChar = True
            _secret.UseSystemPasswordChar = True
            _mode.Items.AddRange(New Object() {"مفتاح API (awk_) — موصى به", "مفتاح التوقيع HMAC"})
            AddHandler _mode.SelectedIndexChanged, Sub() ToggleMode()

            Dim grid = Ui.FormGrid()
            Ui.AddRow(grid, "رابط الـ API", _baseUrl)
            Ui.AddRow(grid, "طريقة المصادقة", _mode)
            Ui.AddRow(grid, "مفتاح API", _apiKey)
            Ui.AddRow(grid, "Domain", _domain)
            Ui.AddRow(grid, "Client ID", _clientId)
            Ui.AddRow(grid, "HMAC Secret", _secret)
            grid.RowCount += 1
            grid.Controls.Add(Ui.Label("القيم من أول شات: الإعدادات ← البيانات والمطورين ← مفاتيح الربط. مفتاح API يحتاج صلاحيات" & vbLf &
                                       "templates:read و messages:send و accounts:read (والفواتير: invoices:send)."), 0, grid.RowCount - 1)
            grid.SetColumnSpan(grid.Controls(grid.Controls.Count - 1), 2)

            Controls.Add(grid)
            Controls.Add(Ui.ButtonBar(Ui.Button("حفظ", AddressOf SaveClicked), Ui.Button("اختبار الاتصال", AddressOf TestClicked)))

            Dim options = Kit.Repository.LoadOptions()
            _baseUrl.Text = options.BaseUrl
            _mode.SelectedIndex = If(options.Mode = AuthMode.Hmac, 1, 0)
            _apiKey.Text = options.ApiKey
            _domain.Text = options.Domain
            _clientId.Text = options.ClientId
            _secret.Text = options.HmacSecret
        End Sub

        Private Sub ToggleMode()
            Dim hmac = _mode.SelectedIndex = 1
            _apiKey.Enabled = Not hmac
            _domain.Enabled = hmac
            _clientId.Enabled = hmac
            _secret.Enabled = hmac
        End Sub

        Private Function Current() As AwalChatOptions
            Return New AwalChatOptions With {
                .BaseUrl = _baseUrl.Text.Trim(), .Mode = If(_mode.SelectedIndex = 1, AuthMode.Hmac, AuthMode.ApiKey),
                .ApiKey = _apiKey.Text.Trim(), .Domain = _domain.Text.Trim(), .ClientId = _clientId.Text.Trim(), .HmacSecret = _secret.Text.Trim()
            }
        End Function

        Private Sub SaveClicked(sender As Object, e As EventArgs)
            If Ui.Busy(Me, Sub() Kit.Repository.SaveOptions(Current())) Then Close()
        End Sub

        Private Sub TestClicked(sender As Object, e As EventArgs)
            Ui.Busy(Me, Sub()
                            Dim lines = New AwalChatClient(Current()).ListWhatsAppNumbers()
                            Ui.ShowInfo(Me, "الاتصال يعمل. أرقام واتساب:" & vbLf & String.Join(vbLf, lines.Select(Function(l) l.ToString())))
                        End Sub)
        End Sub
    End Class

    ''' <summary>The settings: one row per operation (+ branch + recipient).</summary>
    Public Class SettingsListForm
        Inherits Form

        Private ReadOnly _grid As DataGridView = Ui.Grid()
        Private _settings As New List(Of TemplateSetting)()

        Public Sub New()
            Ui.Prepare(Me, "إعدادات الإرسال — قالب لكل عملية", 920, 480)
            Controls.Add(_grid)
            Controls.Add(Ui.ButtonBar(
                Ui.Button("إعداد جديد", Sub() Edit(Nothing)),
                Ui.Button("تعديل", Sub() Edit(Selected())),
                Ui.Button("تفعيل / إيقاف", AddressOf ToggleClicked),
                Ui.Button("حذف", AddressOf DeleteClicked)))
            AddHandler _grid.CellDoubleClick, Sub() Edit(Selected())
            Reload()
        End Sub

        Private Sub Reload()
            Ui.Busy(Me, Sub()
                            Dim names = Kit.Repository.LoadOperations().ToDictionary(Function(o) o.Code, Function(o) o.Name, StringComparer.OrdinalIgnoreCase)
                            _settings = Kit.Repository.LoadSettings()
                            _grid.DataSource = _settings.Select(Function(s) New With {
                                .العملية = If(names.ContainsKey(s.OperationCode), names(s.OperationCode), s.OperationCode),
                                .الفرع = If(String.IsNullOrEmpty(s.BranchId), "كل الفروع", s.BranchId),
                                .المستلم = If(s.RecipientType = "employee", "موظف", "عميل"),
                                .القالب = s.TemplateName & " (" & s.Language & ")",
                                .الحساب = s.AccountName,
                                .الرقم = s.LinePhone,
                                .الحالة = If(s.IsEnabled, "مفعّل", "موقوف")
                            }).ToList()
                        End Sub)
        End Sub

        Private Function Selected() As TemplateSetting
            If _grid.CurrentRow Is Nothing OrElse _grid.CurrentRow.Index >= _settings.Count Then Return Nothing
            Return _settings(_grid.CurrentRow.Index)
        End Function

        ''' <summary>Nothing = a new setting.</summary>
        Private Sub Edit(setting As TemplateSetting)
            Using editor As New SettingEditorForm(setting)
                If editor.ShowDialog(Me) = DialogResult.OK Then Reload()
            End Using
        End Sub

        Private Sub ToggleClicked(sender As Object, e As EventArgs)
            Dim setting = Selected()
            If setting Is Nothing Then Return
            If Ui.Busy(Me, Sub() Kit.Repository.SetSettingEnabled(setting.Id, Not setting.IsEnabled)) Then Reload()
        End Sub

        Private Sub DeleteClicked(sender As Object, e As EventArgs)
            Dim setting = Selected()
            If setting Is Nothing Then Return
            If MessageBox.Show(Me, "حذف إعداد " & setting.OperationCode & "؟ لن يُرسل شيء لهذه العملية بعده (إلا إن وُجد إعداد عام).", "حذف", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) <> DialogResult.Yes Then Return
            If Ui.Busy(Me, Sub() Kit.Repository.DeleteSetting(setting.Id)) Then Reload()
        End Sub
    End Class

    ''' <summary>Fields the user adds for mapping: column of the document, a SELECT with @field parameters, or a constant.</summary>
    Public Class CustomFieldsForm
        Inherits Form

        Private ReadOnly _grid As DataGridView = Ui.Grid()
        Private ReadOnly _key As TextBox = Ui.TextBox(200)
        Private ReadOnly _label As TextBox = Ui.TextBox(200)
        Private ReadOnly _operation As ComboBox = Ui.Combo()
        Private ReadOnly _kind As ComboBox = Ui.Combo()
        Private ReadOnly _path As TextBox = Ui.TextBox(420)
        Private ReadOnly _format As ComboBox = Ui.Combo()
        Private ReadOnly _pattern As TextBox = Ui.TextBox(200)
        Private _fields As New List(Of CustomFieldDefinition)()
        Private _editingId As Integer

        Public Sub New()
            Ui.Prepare(Me, "الحقول المخصصة", 900, 560)
            _operation.Items.Add("كل العمليات")
            For Each op In Kit.Repository.LoadOperations()
                _operation.Items.Add(op)
            Next
            _kind.Items.AddRange(New Object() {"column", "sql", "fixed"})
            _format.Items.AddRange(New Object() {"text", "money", "number", "date", "template"})
            _path.Multiline = True
            _path.Height = 60

            Dim grid = Ui.FormGrid()
            Ui.AddRow(grid, "المفتاح (بالإنجليزية)", _key)
            Ui.AddRow(grid, "الاسم الظاهر", _label)
            Ui.AddRow(grid, "يظهر في", _operation)
            Ui.AddRow(grid, "مصدر القيمة", _kind)
            Ui.AddRow(grid, "العمود / الاستعلام / القيمة", _path)
            Ui.AddRow(grid, "التنسيق", _format)
            Ui.AddRow(grid, "نمط التنسيق (عملة، خانات، yyyy-MM-dd، {value})", _pattern)
            grid.RowCount += 1
            grid.Controls.Add(Ui.Label("column: مفتاح حقل من المستند (مثل customer_name). sql: SELECT يرجع قيمة واحدة، ومعاملاته @اسم_حقل من المستند" & vbLf &
                                       "مثل: SELECT Balance FROM Customers WHERE Mobile = @customer_phone . fixed: قيمة ثابتة."), 0, grid.RowCount - 1)
            grid.SetColumnSpan(grid.Controls(grid.Controls.Count - 1), 2)

            Dim split As New SplitContainer With {.Dock = DockStyle.Fill, .Orientation = Orientation.Horizontal, .SplitterDistance = 220}
            split.Panel1.Controls.Add(_grid)
            split.Panel2.Controls.Add(grid)
            Controls.Add(split)
            Controls.Add(Ui.ButtonBar(Ui.Button("جديد", Sub() Clear()), Ui.Button("حفظ", AddressOf SaveClicked), Ui.Button("حذف", AddressOf DeleteClicked)))
            AddHandler _grid.SelectionChanged, AddressOf SelectionChanged
            Clear()
            Reload()
        End Sub

        Private Sub Reload()
            Ui.Busy(Me, Sub()
                            _fields = Kit.Repository.LoadCustomFields()
                            _grid.DataSource = _fields.Select(Function(f) New With {
                                .المفتاح = f.Key, .الاسم = f.Label, .العملية = If(f.OperationCode, "الكل"), .المصدر = f.SourceKind, .التنسيق = f.Format
                            }).ToList()
                        End Sub)
        End Sub

        Private Sub Clear()
            _editingId = 0
            _key.Text = ""
            _label.Text = ""
            _operation.SelectedIndex = 0
            _kind.SelectedIndex = 0
            _path.Text = ""
            _format.SelectedIndex = 0
            _pattern.Text = ""
        End Sub

        Private Sub SelectionChanged(sender As Object, e As EventArgs)
            If _grid.CurrentRow Is Nothing OrElse _grid.CurrentRow.Index >= _fields.Count Then Return
            Dim f = _fields(_grid.CurrentRow.Index)
            _editingId = f.Id
            _key.Text = f.Key
            _label.Text = f.Label
            _operation.SelectedIndex = 0
            For i = 1 To _operation.Items.Count - 1
                If DirectCast(_operation.Items(i), OperationDefinition).Code = f.OperationCode Then _operation.SelectedIndex = i
            Next
            _kind.SelectedItem = f.SourceKind
            _path.Text = f.SourcePath
            _format.SelectedItem = f.Format
            _pattern.Text = f.FormatPattern
        End Sub

        Private Sub SaveClicked(sender As Object, e As EventArgs)
            If Not System.Text.RegularExpressions.Regex.IsMatch(_key.Text.Trim(), "^[a-z][a-z0-9_]{1,49}$") Then
                Ui.ShowInfo(Me, "المفتاح: حروف إنجليزية صغيرة وأرقام و _ (مثل contract_no).")
                Return
            End If
            Dim op = TryCast(_operation.SelectedItem, OperationDefinition)
            Dim field As New CustomFieldDefinition With {
                .Id = _editingId, .Key = _key.Text.Trim(), .Label = _label.Text.Trim(), .OperationCode = If(op Is Nothing, Nothing, op.Code),
                .SourceKind = CStr(_kind.SelectedItem), .SourcePath = _path.Text.Trim(), .Format = CStr(_format.SelectedItem), .FormatPattern = _pattern.Text.Trim()
            }
            If Ui.Busy(Me, Sub() Kit.Repository.SaveCustomField(field)) Then
                Clear()
                Reload()
            End If
        End Sub

        Private Sub DeleteClicked(sender As Object, e As EventArgs)
            If _editingId = 0 Then Return
            If MessageBox.Show(Me, "حذف الحقل؟ الإعدادات المربوطة به ستفشل حتى يُعاد ربطها.", "حذف", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) <> DialogResult.Yes Then Return
            If Ui.Busy(Me, Sub() Kit.Repository.DeleteCustomField(_editingId)) Then
                Clear()
                Reload()
            End If
        End Sub
    End Class

    ''' <summary>Every send: status, error and a resend of failed rows.</summary>
    Public Class SendLogForm
        Inherits Form

        Private ReadOnly _grid As DataGridView = Ui.Grid()
        Private _rows As New List(Of SendLogEntry)()

        Public Sub New()
            Ui.Prepare(Me, "سجل الإرسال", 1000, 500)
            Controls.Add(_grid)
            Controls.Add(Ui.ButtonBar(Ui.Button("تحديث", Sub() Reload()), Ui.Button("إعادة إرسال الفاشل", AddressOf ResendClicked),
                                      Ui.Button("حالة الفاتورة (الطريقة 2)", AddressOf RefreshInvoiceClicked)))
            Reload()
        End Sub

        Private Sub Reload()
            Ui.Busy(Me, Sub()
                            _rows = Kit.Repository.LoadLog()
                            _grid.DataSource = _rows.Select(Function(r) New With {
                                .الوقت = r.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), .العملية = r.OperationCode, .المستند = r.DocumentId,
                                .الفرع = r.BranchId, .المستلم = r.RecipientPhone, .الطريقة = r.Method, .الحالة = r.Status,
                                .HTTP = r.HttpStatus, .wamid = r.Wamid, .الخطأ = If(r.ErrorCode, "") & " " & If(r.ErrorMessage, ""), .المحاولات = r.Attempts
                            }).ToList()
                        End Sub)
        End Sub

        Private Function Selected() As SendLogEntry
            If _grid.CurrentRow Is Nothing OrElse _grid.CurrentRow.Index >= _rows.Count Then Return Nothing
            Return _rows(_grid.CurrentRow.Index)
        End Function

        Private Sub ResendClicked(sender As Object, e As EventArgs)
            Dim row = Selected()
            If row Is Nothing OrElse row.Status <> "failed" OrElse row.Method <> "template" Then
                Ui.ShowInfo(Me, "اختر صفًا فاشلًا من الطريقة 1.")
                Return
            End If
            Ui.Busy(Me, Sub()
                            Dim result = Kit.Sender().Send(row.OperationCode, row.DocumentId, row.BranchId)
                            Ui.ShowInfo(Me, result.ToString() & If(result.TemplateChanged, vbLf & "القالب تغيّر في واتساب: افتح الإعداد وأعد الربط.", ""))
                        End Sub)
            Reload()
        End Sub

        Private Sub RefreshInvoiceClicked(sender As Object, e As EventArgs)
            Dim row = Selected()
            If row Is Nothing OrElse row.Method <> "invoice" Then Return
            Ui.Busy(Me, Sub() Ui.ShowInfo(Me, "الحالة: " & New InvoiceSender(Kit.Repository, Kit.Client()).Refresh(row)))
            Reload()
        End Sub
    End Class

    ''' <summary>Test: what the ERP does after saving a document (method 1 or 2).</summary>
    Public Class DemoSendForm
        Inherits Form

        Private ReadOnly _operation As ComboBox = Ui.Combo()
        Private ReadOnly _document As TextBox = Ui.TextBox()
        Private ReadOnly _branch As TextBox = Ui.TextBox()
        Private ReadOnly _recipient As ComboBox = Ui.Combo()
        Private ReadOnly _output As New TextBox With {.Multiline = True, .ReadOnly = True, .ScrollBars = ScrollBars.Both, .Dock = DockStyle.Fill, .RightToLeft = RightToLeft.No, .Font = New Font("Consolas", 9)}

        Public Sub New()
            Ui.Prepare(Me, "تجربة: إرسال مستند", 760, 520)
            For Each op In Kit.Repository.LoadOperations()
                _operation.Items.Add(op)
            Next
            If _operation.Items.Count > 0 Then _operation.SelectedIndex = 0
            _recipient.Items.AddRange(New Object() {"عميل", "موظف"})
            _recipient.SelectedIndex = 0

            Dim grid = Ui.FormGrid()
            Ui.AddRow(grid, "العملية", _operation)
            Ui.AddRow(grid, "رقم المستند", _document)
            Ui.AddRow(grid, "الفرع (اختياري)", _branch)
            Ui.AddRow(grid, "المستلم", _recipient)
            Controls.Add(_output)
            Controls.Add(grid)
            Controls.Add(Ui.ButtonBar(Ui.Button("إرسال (الطريقة 1: القالب)", AddressOf SendClicked)))
        End Sub

        Private Sub SendClicked(sender As Object, e As EventArgs)
            Dim op = TryCast(_operation.SelectedItem, OperationDefinition)
            If op Is Nothing OrElse _document.Text.Trim() = "" Then Return
            Ui.Busy(Me, Sub()
                            Dim result = Kit.Sender().Send(op.Code, _document.Text.Trim(), If(_branch.Text.Trim() = "", Nothing, _branch.Text.Trim()),
                                                           If(_recipient.SelectedIndex = 1, "employee", "customer"))
                            _output.Text = "النتيجة: " & result.ToString() & Environment.NewLine & "wamid: " & result.Wamid & Environment.NewLine & Environment.NewLine &
                                           If(result.Request Is Nothing, "", Json.Serialize(result.Request))
                        End Sub)
        End Sub
    End Class

End Namespace
