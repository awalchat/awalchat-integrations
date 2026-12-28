Imports System.Collections.Generic
Imports System.Data.SqlClient
Imports System.Globalization
Imports System.Linq
Imports AwalChat.ErpKit

Namespace AwalChat.ErpKit.WinForms

    ''' <summary>
    ''' The setting of one operation (same idea as AwalChat's Settings > Integrations > ERP setting editor):
    '''   1. operation + branch (empty = all branches) + recipient (customer / employee)
    '''   2. template from GET /v2/templates, shown with its WhatsApp account and numbers (filter by account)
    '''   3. sending number: only the numbers of the template's account
    '''   4. one row per value the template needs: ready field | custom field | fixed value, + format
    '''   5. preview with a real document, test send to a test number, save
    ''' </summary>
    Public Class SettingEditorForm
        Inherits Form

        Private ReadOnly _setting As TemplateSetting
        Private _operations As List(Of OperationDefinition)
        Private _customFields As List(Of CustomFieldDefinition)
        Private _templates As New List(Of TemplateInfo)()
        Private _template As TemplateInfo
        Private _fields As New List(Of MappingField)()
        Private ReadOnly _rows As New Dictionary(Of String, MappingRow)()

        Private ReadOnly _operation As ComboBox = Ui.Combo()
        Private ReadOnly _branch As TextBox = Ui.TextBox(160)
        Private ReadOnly _recipient As ComboBox = Ui.Combo()
        Private ReadOnly _enabled As New CheckBox With {.Text = "مفعّل", .Checked = True, .AutoSize = True}
        Private ReadOnly _account As ComboBox = Ui.Combo()
        Private ReadOnly _templateBox As ComboBox = Ui.Combo()
        Private ReadOnly _accountLabel As Label = Ui.Label("")
        Private ReadOnly _line As ComboBox = Ui.Combo()
        Private ReadOnly _mediaMode As ComboBox = Ui.Combo()
        Private ReadOnly _directSend As New CheckBox With {.Text = "إرسال مباشر (direct_send) — للخدمة والتحقق فقط", .AutoSize = True}
        Private ReadOnly _mapping As New TableLayoutPanel With {.ColumnCount = 5, .AutoSize = True, .Dock = DockStyle.Top, .Padding = New Padding(8)}
        Private ReadOnly _testDocument As TextBox = Ui.TextBox(140)
        Private ReadOnly _testPhone As TextBox = Ui.TextBox(140)
        Private ReadOnly _preview As New TextBox With {.Multiline = True, .ReadOnly = True, .ScrollBars = ScrollBars.Vertical, .Dock = DockStyle.Fill}

        Private Class MappingRow
            Public Field As MappingField
            Public Source As ComboBox
            Public Value As ComboBox
            Public Format As ComboBox
            Public Pattern As TextBox
        End Class

        Public Sub New(setting As TemplateSetting)
            _setting = If(setting, New TemplateSetting())
            Ui.Prepare(Me, If(setting Is Nothing, "إعداد جديد", "تعديل الإعداد"), 1080, 720)
            _operations = Kit.Repository.LoadOperations()
            _operation.Items.AddRange(_operations.Cast(Of Object)().ToArray())
            _recipient.Items.AddRange(New Object() {"عميل", "موظف"})
            _mediaMode.Items.AddRange(New Object() {"رابط https", "ملف من المستند (media_file_path)"})
            _account.Items.Add("كل الحسابات")
            _account.SelectedIndex = 0
            _templateBox.Width = 560
            _templateBox.DropDownWidth = 760

            Dim top = Ui.FormGrid()
            Dim who As New FlowLayoutPanel With {.AutoSize = True}
            who.Controls.AddRange(New Control() {_operation, Ui.Label("الفرع:"), _branch, Ui.Label("المستلم:"), _recipient, _enabled})
            Ui.AddRow(top, "العملية", who)
            Dim pick As New FlowLayoutPanel With {.AutoSize = True}
            pick.Controls.AddRange(New Control() {Ui.Button("جلب القوالب", AddressOf LoadTemplatesClicked), Ui.Label("الحساب:"), _account})
            Ui.AddRow(top, "القوالب", pick)
            Ui.AddRow(top, "القالب", _templateBox)
            Ui.AddRow(top, "حساب واتساب", _accountLabel)
            Ui.AddRow(top, "رقم الإرسال", _line)
            Ui.AddRow(top, "رأس الوسائط", _mediaMode)
            Ui.AddRow(top, "", _directSend)

            Dim mappingScroll As New Panel With {.Dock = DockStyle.Fill, .AutoScroll = True}
            mappingScroll.Controls.Add(_mapping)

            Dim test As New FlowLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .Padding = New Padding(6)}
            test.Controls.AddRange(New Control() {Ui.Label("مستند للتجربة:"), _testDocument, Ui.Button("معاينة", AddressOf PreviewClicked),
                                                  Ui.Label("رقم اختبار:"), _testPhone, Ui.Button("إرسال تجريبي", AddressOf TestSendClicked)})
            Dim bottom As New Panel With {.Dock = DockStyle.Bottom, .Height = 190}
            bottom.Controls.Add(_preview)
            bottom.Controls.Add(test)

            Controls.Add(mappingScroll)
            Controls.Add(bottom)
            Controls.Add(top)
            Controls.Add(Ui.ButtonBar(Ui.Button("حفظ", AddressOf SaveClicked), Ui.Button("إلغاء", Sub() Close())))

            AddHandler _operation.SelectedIndexChanged, Sub() RebuildRows()
            AddHandler _recipient.SelectedIndexChanged, Sub() RebuildRows()
            AddHandler _account.SelectedIndexChanged, Sub() FillTemplates()
            AddHandler _templateBox.SelectedIndexChanged, AddressOf TemplateChanged
            AddHandler _mediaMode.SelectedIndexChanged, Sub() RebuildRows()

            _recipient.SelectedIndex = If(_setting.RecipientType = "employee", 1, 0)
            _branch.Text = _setting.BranchId
            _enabled.Checked = _setting.IsEnabled
            _directSend.Checked = _setting.DeliveryMode = "direct_send"
            Dim index = _operations.FindIndex(Function(o) o.Code = _setting.OperationCode)
            _operation.SelectedIndex = If(index >= 0, index, If(_operations.Count > 0, 0, -1))
            _mediaMode.SelectedIndex = If(TemplateRequestBuilder.UploadsMediaFile(_setting), 1, 0)
            If _setting.Id <> 0 Then LoadTemplatesClicked(Nothing, EventArgs.Empty)
        End Sub

        Private ReadOnly Property Operation As OperationDefinition
            Get
                Return TryCast(_operation.SelectedItem, OperationDefinition)
            End Get
        End Property

        ' ------------------------------------------------------------ templates

        Private Sub LoadTemplatesClicked(sender As Object, e As EventArgs)
            Ui.Busy(Me, Sub()
                            _templates = Kit.Client().ListTemplates()
                            _account.Items.Clear()
                            _account.Items.Add("كل الحسابات")
                            For Each accountName In _templates.Where(Function(t) Not String.IsNullOrEmpty(t.AccountName)).Select(Function(t) t.AccountName).Distinct()
                                _account.Items.Add(accountName)
                            Next
                            _account.SelectedIndex = 0
                            FillTemplates()
                        End Sub)
        End Sub

        Private Sub FillTemplates()
            Dim account = If(_account.SelectedIndex > 0, CStr(_account.SelectedItem), Nothing)
            _templateBox.Items.Clear()
            For Each t In _templates.Where(Function(x) account Is Nothing OrElse x.AccountName = account).OrderBy(Function(x) x.Name)
                _templateBox.Items.Add(t)
            Next
            ' Editing: select the saved template.
            For i = 0 To _templateBox.Items.Count - 1
                Dim t = DirectCast(_templateBox.Items(i), TemplateInfo)
                If t.Name = _setting.TemplateName AndAlso t.Language = _setting.Language Then _templateBox.SelectedIndex = i
            Next
        End Sub

        Private Sub TemplateChanged(sender As Object, e As EventArgs)
            Dim listed = TryCast(_templateBox.SelectedItem, TemplateInfo)
            If listed Is Nothing Then Return
            If Not listed.CanSend Then
                Ui.ShowInfo(Me, "لا يوجد في مساحة العمل رقم من حساب هذا القالب، فلا يمكن إرساله.")
                Return
            End If
            ' show returns what the list leaves out (a LOCATION header) and the full template.
            Ui.Busy(Me, Sub() _template = Kit.Client().ShowTemplate(listed.Name, listed.Language))
            If _template Is Nothing Then Return

            _accountLabel.Text = If(_template.AccountName, "") & "   ·   " & _template.Category & "   ·   " & If(_template.IsNamed, "متغيرات مسمّاة", "متغيرات مرقّمة")
            _line.Items.Clear()
            For Each line In _template.Lines
                _line.Items.Add(line)
            Next
            Dim saved = _template.Lines.FindIndex(Function(l) l.PhoneNumberId = _setting.PhoneNumberId)
            Dim fallback = _template.Lines.FindIndex(Function(l) l.IsDefault)
            _line.SelectedIndex = If(saved >= 0, saved, If(fallback >= 0, fallback, 0))
            _mediaMode.Enabled = _template.Header IsNot Nothing AndAlso {"IMAGE", "VIDEO", "DOCUMENT"}.Contains(UCase(_template.Header.Type))
            _directSend.Enabled = _template.Category = "UTILITY" OrElse _template.IsAuthentication
            If Not _directSend.Enabled Then _directSend.Checked = False
            RebuildRows()
        End Sub

        ' ------------------------------------------------------------ mapping rows

        Private Sub RebuildRows()
            _mapping.SuspendLayout()
            _mapping.Controls.Clear()
            _mapping.RowStyles.Clear()
            _mapping.RowCount = 0
            _rows.Clear()
            If _template Is Nothing OrElse Operation Is Nothing Then
                _mapping.ResumeLayout()
                Return
            End If

            _customFields = Kit.Repository.LoadCustomFields(Operation.Code)
            Dim recipientType = If(_recipient.SelectedIndex = 1, "employee", "customer")
            _fields = TemplateFieldBuilder.Fields(_template, recipientType)
            Dim mediaMode As String = Nothing
            Dim saved = If(_setting.Id <> 0 AndAlso _setting.TemplateName = _template.Name, MappingComposer.Decompose(_setting, mediaMode), New Dictionary(Of String, Dictionary(Of String, Object))())

            AddHeaderRow()
            For Each field In _fields
                If field.Part = "header" AndAlso field.Key = "media" AndAlso _mediaMode.SelectedIndex = 1 Then
                    AddNoteRow(field.Label & ": الملف من عمود media_file_path في استعلام المستند")
                    Continue For
                End If
                Dim spec As Dictionary(Of String, Object) = Nothing
                saved.TryGetValue(field.Part & ":" & field.Key, spec)
                AddMappingRow(field, spec)
            Next
            If _template.IsAuthentication Then AddNoteRow("قالب تحقق: حقل واحد للرمز. أول شات يضع الرمز نفسه في زر النسخ تلقائيًا.")
            _mapping.ResumeLayout()
        End Sub

        Private Sub AddHeaderRow()
            _mapping.RowCount += 1
            Dim captions = {"القيمة في القالب", "المصدر", "الحقل / القيمة", "التنسيق", "نمط (عملة، خانات، تاريخ، {value})"}
            For i = 0 To captions.Length - 1
                _mapping.Controls.Add(Ui.Label(captions(i), True), i, 0)
            Next
        End Sub

        Private Sub AddNoteRow(text As String)
            _mapping.RowCount += 1
            Dim note = Ui.Label(text)
            note.ForeColor = SystemColors.GrayText
            _mapping.Controls.Add(note, 0, _mapping.RowCount - 1)
            _mapping.SetColumnSpan(note, 5)
        End Sub

        Private Sub AddMappingRow(field As MappingField, spec As Dictionary(Of String, Object))
            Dim row As New MappingRow With {.Field = field, .Source = Ui.Combo(), .Value = Ui.Combo(True), .Format = Ui.Combo(), .Pattern = Ui.TextBox(150)}
            row.Source.Width = 120
            row.Format.Width = 100
            row.Source.Items.AddRange(New Object() {"حقل جاهز", "حقل مخصص", "قيمة ثابتة"})
            row.Format.Items.AddRange(New Object() {"text", "money", "number", "date", "template"})
            AddHandler row.Source.SelectedIndexChanged, Sub() FillValues(row)

            Dim source = If(spec Is Nothing, "field", If(Json.GetString(spec, "source"), "field"))
            row.Source.SelectedIndex = If(source = "custom", 1, If(source = "fixed", 2, 0))
            FillValues(row)
            If spec IsNot Nothing Then
                row.Value.Text = If(source = "fixed", Json.GetString(spec, "value"), Json.GetString(spec, "key"))
                For Each item In row.Value.Items
                    If ValueKey(item) = row.Value.Text Then row.Value.SelectedItem = item
                Next
                row.Format.SelectedItem = If(Json.GetString(spec, "format"), "text")
                row.Pattern.Text = If(Json.GetString(spec, "currency"), If(Json.GetString(spec, "decimals"), Json.GetString(spec, "pattern")))
            Else
                row.Format.SelectedIndex = If(field.Variable IsNot Nothing AndAlso field.Variable.DataType = "currency", 1, If(field.Variable IsNot Nothing AndAlso field.Variable.DataType = "date", 3, 0))
            End If

            Dim caption = field.Label & If(field.IsOptional, " (اختياري)", "") & If(String.IsNullOrEmpty(field.Example), "", "   مثال: " & field.Example)
            _mapping.RowCount += 1
            Dim r = _mapping.RowCount - 1
            _mapping.Controls.Add(Ui.Label(caption), 0, r)
            _mapping.Controls.Add(row.Source, 1, r)
            _mapping.Controls.Add(row.Value, 2, r)
            _mapping.Controls.Add(row.Format, 3, r)
            _mapping.Controls.Add(row.Pattern, 4, r)
            _rows(field.Part & ":" & field.Key) = row
        End Sub

        Private Sub FillValues(row As MappingRow)
            row.Value.Items.Clear()
            row.Value.Text = ""
            Select Case row.Source.SelectedIndex
                Case 0
                    row.Value.DropDownStyle = ComboBoxStyle.DropDownList
                    row.Value.Items.AddRange(Operation.Fields.Cast(Of Object)().ToArray())
                Case 1
                    row.Value.DropDownStyle = ComboBoxStyle.DropDownList
                    row.Value.Items.AddRange(_customFields.Select(Function(c) CType(New OperationField With {.Key = c.Key, .Label = c.Label}, Object)).ToArray())
                Case Else
                    row.Value.DropDownStyle = ComboBoxStyle.Simple
                    row.Value.Height = 24
            End Select
        End Sub

        Private Shared Function ValueKey(item As Object) As String
            Dim field = TryCast(item, OperationField)
            Return If(field Is Nothing, Convert.ToString(item), field.Key)
        End Function

        ' ------------------------------------------------------------ compose / preview / send / save

        Private Function Compose() As TemplateSetting
            If _template Is Nothing Then Throw New MappingException("اختر القالب.")
            Dim line = TryCast(_line.SelectedItem, LineInfo)
            If line Is Nothing Then Throw New MappingException("اختر رقم الإرسال.")

            Dim choices As New Dictionary(Of String, Dictionary(Of String, Object))()
            For Each pair In _rows
                Dim row = pair.Value
                Dim fixedValue = row.Source.SelectedIndex = 2
                Dim key = If(fixedValue, row.Value.Text.Trim(), ValueKey(row.Value.SelectedItem))
                If String.IsNullOrEmpty(key) Then Continue For
                Dim format = CStr(row.Format.SelectedItem)
                Dim pattern = row.Pattern.Text.Trim()
                Dim spec = MappingComposer.Spec(If(row.Source.SelectedIndex = 1, "custom", If(fixedValue, "fixed", "field")), key, format,
                                                If(format = "date" OrElse format = "template", pattern, Nothing), If(format = "money", pattern, Nothing))
                If format = "number" AndAlso pattern <> "" Then spec("decimals") = Integer.Parse(pattern, CultureInfo.InvariantCulture)
                choices(pair.Key) = spec
            Next
            If _mediaMode.SelectedIndex = 1 Then choices("header:media") = New Dictionary(Of String, Object) From {{"source", "file"}}

            Dim result As New TemplateSetting With {
                .Id = _setting.Id, .OperationCode = Operation.Code, .BranchId = If(_branch.Text.Trim() = "", Nothing, _branch.Text.Trim()),
                .RecipientType = If(_recipient.SelectedIndex = 1, "employee", "customer"), .IsEnabled = _enabled.Checked,
                .PhoneNumberId = line.PhoneNumberId, .LinePhone = line.Phone, .DeliveryMode = If(_directSend.Checked, "direct_send", Nothing)
            }
            MappingComposer.Compose(_template, _fields, choices, If(_mediaMode.SelectedIndex = 1, "file", "url"), result)
            Return result
        End Function

        Private Function TestDocument() As ErpDocument
            If _testDocument.Text.Trim() = "" Then Throw New MappingException("اكتب رقم مستند للتجربة.")
            Dim document = Kit.Documents.Load(Operation.Code, _testDocument.Text.Trim())
            If document Is Nothing Then Throw New MappingException("المستند غير موجود.")
            Return document
        End Function

        Private Sub PreviewClicked(sender As Object, e As EventArgs)
            Ui.Busy(Me, Sub()
                            Dim request = Kit.Sender().Preview(Compose(), TestDocument())
                            _preview.Text = TemplatePreview.Render(_template, request).Replace(vbLf, Environment.NewLine) &
                                            Environment.NewLine & Environment.NewLine & Json.Serialize(request)
                        End Sub)
        End Sub

        ''' <summary>Builds from the test document and sends to the test number only (its own uuid, not logged).</summary>
        Private Sub TestSendClicked(sender As Object, e As EventArgs)
            Ui.Busy(Me, Sub()
                            Dim phone = PhoneNormalizer.Normalize(_testPhone.Text)
                            If phone Is Nothing Then Throw New MappingException("رقم الاختبار غير صحيح.")
                            Dim setting = Compose()
                            Dim document = TestDocument()
                            Dim request = Kit.Sender().Preview(setting, document)
                            request("phone") = phone
                            request("uuid") = "test-" & Guid.NewGuid().ToString("N").Substring(0, 20)
                            Dim mediaFile = If(TemplateRequestBuilder.UploadsMediaFile(setting), document.MediaFilePath, Nothing)
                            Dim response = Kit.Client().SendTemplate(request, mediaFile)
                            Ui.ShowInfo(Me, If(response.IsSuccess, "أُرسلت. wamid: " & response.Wamid, "رُفضت (" & response.StatusCode.ToString(CultureInfo.InvariantCulture) & "): " & response.ErrorMessage))
                        End Sub)
        End Sub

        Private Sub SaveClicked(sender As Object, e As EventArgs)
            Try
                Dim setting = Compose()
                Kit.Repository.SaveSetting(setting, Kit.UserName)
                DialogResult = DialogResult.OK
                Close()
            Catch ex As SqlException When ex.Number = 2627 OrElse ex.Number = 2601
                Ui.ShowInfo(Me, "يوجد إعداد آخر لهذه العملية والفرع والمستلم. عدّله بدل إنشاء إعداد جديد.")
            Catch ex As Exception
                Ui.ShowError(Me, ex)
            End Try
        End Sub

    End Class

End Namespace
