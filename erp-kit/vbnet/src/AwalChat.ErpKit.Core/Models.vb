Imports System.Collections.Generic
Imports System.Linq

Namespace AwalChat.ErpKit

    Public Enum AuthMode
        ''' <summary>X-Awal-Api-Key: awk_... (Settings > Integrations > API &amp; webhooks > API keys). Recommended.</summary>
        ApiKey = 0
        ''' <summary>Workspace HMAC key: X-Client-ID, X-Domain, X-Timestamp, X-Awal-Signature-256.</summary>
        Hmac = 1
    End Enum

    ''' <summary>Connection settings (stored encrypted by the ERP, never in source code).</summary>
    Public Class AwalChatOptions
        Public Property BaseUrl As String = "https://api.awalchat.com/api/developer"
        Public Property Mode As AuthMode = AuthMode.ApiKey
        Public Property ApiKey As String
        Public Property Domain As String
        Public Property ClientId As String
        Public Property HmacSecret As String
        Public Property TimeoutSeconds As Integer = 30
        ''' <summary>Attempts for 429 / 5xx / network errors (the request uuid prevents a double send).</summary>
        Public Property MaxAttempts As Integer = 3
    End Class

    ''' <summary>A WhatsApp number that can send a template (lines[] of GET /v2/templates).</summary>
    Public Class LineInfo
        Public Property PhoneNumberId As String
        Public Property Phone As String
        Public Property Name As String
        Public Property Status As String
        Public Property IsDefault As Boolean

        Public Shared Function FromJson(obj As Dictionary(Of String, Object)) As LineInfo
            Return New LineInfo With {
                .PhoneNumberId = Json.GetString(obj, "phone_number_id"),
                .Phone = Json.GetString(obj, "phone"),
                .Name = Json.GetString(obj, "name"),
                .Status = Json.GetString(obj, "status"),
                .IsDefault = Json.GetBool(obj, "is_default")
            }
        End Function

        Public Overrides Function ToString() As String
            Return If(Name, "") & "  (" & If(Phone, PhoneNumberId) & ")" & If(IsDefault, "  ★", "")
        End Function
    End Class

    ''' <summary>One value a template needs (header, body variable or button).</summary>
    Public Class TemplateVariable
        ''' <summary>header | body | buttons</summary>
        Public Property Part As String
        ''' <summary>header: TEXT/IMAGE/VIDEO/DOCUMENT/LOCATION; buttons: URL/COPY_CODE/FLOW; body: Nothing</summary>
        Public Property Type As String
        ''' <summary>Body: {{index}} of a POSITIONAL template. Buttons: the button position from 0.</summary>
        Public Property Index As Integer?
        ''' <summary>Body: name of a NAMED template. Buttons of a NAMED template: the button's name (sent back).</summary>
        Public Property Name As String
        Public Property DataType As String
        Public Property Example As String
        ''' <summary>FLOW buttons: the screen fields that may be pre-filled.</summary>
        Public Property FlowFields As New List(Of String)()

        Public Shared Function FromJson(part As String, obj As Dictionary(Of String, Object)) As TemplateVariable
            Dim variable As New TemplateVariable With {
                .Part = part,
                .Type = Json.GetString(obj, "type"),
                .Name = Json.GetString(obj, "name"),
                .DataType = Json.GetString(obj, "data_type"),
                .Example = Json.GetString(obj, "example")
            }
            If Json.GetValue(obj, "index") IsNot Nothing Then variable.Index = Json.GetInt(obj, "index", 0)
            For Each field In Json.GetList(obj, "data")
                Dim name = Json.GetString(Json.AsObject(field), "name")
                If Not String.IsNullOrEmpty(name) Then variable.FlowFields.Add(name)
            Next
            Return variable
        End Function
    End Class

    ''' <summary>A template as GET /v2/templates (or /v2/templates/show) returns it.</summary>
    Public Class TemplateInfo
        Public Property Name As String
        Public Property Language As String
        Public Property Status As String
        Public Property Category As String
        ''' <summary>POSITIONAL ({{1}}) or NAMED ({{customer_name}}).</summary>
        Public Property ParameterFormat As String = "POSITIONAL"
        Public Property MessageText As String
        Public Property Header As TemplateVariable
        Public Property Body As New List(Of TemplateVariable)()
        Public Property Buttons As New List(Of TemplateVariable)()
        ''' <summary>The WhatsApp account the template is approved on (account.name).</summary>
        Public Property AccountName As String
        ''' <summary>The numbers that can send it. Empty = no number of this workspace can send it.</summary>
        Public Property Lines As New List(Of LineInfo)()
        ''' <summary>The template JSON as received (kept as a snapshot with the setting).</summary>
        Public Property Raw As Dictionary(Of String, Object)

        Public ReadOnly Property IsNamed As Boolean
            Get
                Return String.Equals(ParameterFormat, "NAMED", StringComparison.OrdinalIgnoreCase)
            End Get
        End Property

        Public ReadOnly Property IsAuthentication As Boolean
            Get
                Return String.Equals(Category, "AUTHENTICATION", StringComparison.OrdinalIgnoreCase)
            End Get
        End Property

        Public ReadOnly Property CanSend As Boolean
            Get
                Return String.Equals(Status, "APPROVED", StringComparison.OrdinalIgnoreCase) AndAlso Lines.Count > 0
            End Get
        End Property

        Public Shared Function FromJson(obj As Dictionary(Of String, Object)) As TemplateInfo
            Dim template As New TemplateInfo With {
                .Raw = obj,
                .Name = Json.GetString(obj, "name"),
                .Language = Json.GetString(obj, "language"),
                .Status = If(Json.GetString(obj, "status"), "APPROVED"),
                .Category = Json.GetString(obj, "category"),
                .ParameterFormat = If(Json.GetString(obj, "parameter_format"), "POSITIONAL"),
                .MessageText = Json.GetString(obj, "message_text"),
                .AccountName = Json.GetString(Json.GetObject(obj, "account"), "name")
            }
            Dim variables = Json.GetObject(obj, "variables")
            Dim header = Json.GetObject(variables, "header")
            If header IsNot Nothing Then template.Header = TemplateVariable.FromJson("header", header)
            For Each item In Json.GetList(variables, "body")
                template.Body.Add(TemplateVariable.FromJson("body", Json.AsObject(item)))
            Next
            For Each item In Json.GetList(variables, "buttons")
                template.Buttons.Add(TemplateVariable.FromJson("buttons", Json.AsObject(item)))
            Next
            For Each item In Json.GetList(obj, "lines")
                template.Lines.Add(LineInfo.FromJson(Json.AsObject(item)))
            Next
            Return template
        End Function

        ''' <summary>"name — language — account (numbers)": the text of the template picker.</summary>
        Public ReadOnly Property DisplayText As String
            Get
                Dim account = If(String.IsNullOrEmpty(AccountName), "بلا رقم في المساحة", AccountName)
                Dim phones = String.Join("، ", Lines.Select(Function(l) If(l.Phone, l.PhoneNumberId)))
                Return Name & " — " & Language & " — " & account & If(phones.Length > 0, " (" & phones & ")", "")
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return DisplayText
        End Function
    End Class

    ''' <summary>A document of the ERP (invoice, voucher, return, employee...) with its values by key.</summary>
    Public Class ErpDocument
        Public Property Id As String
        ''' <summary>Ready fields of the operation (customer_name, invoice_number, ...).</summary>
        Public Property Fields As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        ''' <summary>Values of the user's custom fields (filled by the document source from their definitions).</summary>
        Public Property Custom As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        ''' <summary>Local path of a file to upload as the media header (multipart), when the setting says media = file.</summary>
        Public Property MediaFilePath As String
    End Class

    ''' <summary>
    ''' The setting of ONE operation (+ optional branch + recipient type): template, number and mapping.
    ''' Each operation has its own setting: sales invoice, receipt voucher, payment voucher, return, employee notice...
    ''' Mapping/Recipient keep the JSON shape documented in the kit (examples/template-types.json).
    ''' </summary>
    Public Class TemplateSetting
        Public Property Id As Integer
        Public Property OperationCode As String
        ''' <summary>Nothing = every branch (general setting of the operation).</summary>
        Public Property BranchId As String
        ''' <summary>customer | employee</summary>
        Public Property RecipientType As String = "customer"
        Public Property IsEnabled As Boolean = True
        Public Property TemplateName As String
        Public Property Language As String
        Public Property Category As String
        Public Property ParameterFormat As String
        Public Property AccountName As String
        Public Property PhoneNumberId As String
        Public Property LinePhone As String
        ''' <summary>Nothing or "direct_send" (UTILITY / AUTHENTICATION only).</summary>
        Public Property DeliveryMode As String
        ''' <summary>{"phone": spec, "name": spec | null}</summary>
        Public Property Recipient As New Dictionary(Of String, Object)()
        ''' <summary>{"header": spec | null, "body": [spec...], "buttons": [spec...]}</summary>
        Public Property Mapping As New Dictionary(Of String, Object)()
        ''' <summary>The template JSON when the setting was saved (to detect a changed template).</summary>
        Public Property TemplateSnapshotJson As String

        Public Shared Function FromJson(obj As Dictionary(Of String, Object)) As TemplateSetting
            Return New TemplateSetting With {
                .Id = Json.GetInt(obj, "id", 0),
                .OperationCode = Json.GetString(obj, "operation_code"),
                .BranchId = Json.GetString(obj, "branch_id"),
                .RecipientType = If(Json.GetString(obj, "recipient_type"), "customer"),
                .IsEnabled = Json.GetValue(obj, "is_enabled") Is Nothing OrElse Json.GetBool(obj, "is_enabled"),
                .TemplateName = Json.GetString(obj, "template_name"),
                .Language = Json.GetString(obj, "language"),
                .AccountName = Json.GetString(obj, "account_name"),
                .PhoneNumberId = Json.GetString(obj, "phone_number_id"),
                .DeliveryMode = Json.GetString(obj, "delivery_mode"),
                .Recipient = If(Json.GetObject(obj, "recipient"), New Dictionary(Of String, Object)()),
                .Mapping = If(Json.GetObject(obj, "mapping"), New Dictionary(Of String, Object)())
            }
        End Function
    End Class

    ''' <summary>A field the user adds for mapping (e.g. contract_no, customer balance).</summary>
    Public Class CustomFieldDefinition
        Public Property Id As Integer
        Public Property Key As String
        Public Property Label As String
        ''' <summary>Nothing = every operation.</summary>
        Public Property OperationCode As String
        ''' <summary>
        ''' column = a key of the document's own fields;
        ''' sql    = a SELECT returning one value, with @field parameters from the document (written by the ERP admin);
        ''' fixed  = a constant.
        ''' </summary>
        Public Property SourceKind As String = "column"
        Public Property SourcePath As String
        ''' <summary>text | number | money | date | template (applied when mapped, see ValueResolver).</summary>
        Public Property Format As String = "text"
        Public Property FormatPattern As String
    End Class

    ''' <summary>A ready field of an operation (shown in the mapping lists).</summary>
    Public Class OperationField
        Public Property Key As String
        Public Property Label As String
        Public Overrides Function ToString() As String
            Return Label & "  [" & Key & "]"
        End Function
    End Class

    ''' <summary>An operation that can send a template (sales_invoice, receipt_voucher, ...).</summary>
    Public Class OperationDefinition
        Public Property Code As String
        Public Property Name As String
        Public Property Fields As New List(Of OperationField)()
        Public Overrides Function ToString() As String
            Return Name & "  [" & Code & "]"
        End Function
    End Class

    Public Class MappingException
        Inherits Exception
        Public Sub New(message As String)
            MyBase.New(message)
        End Sub
    End Class

End Namespace
