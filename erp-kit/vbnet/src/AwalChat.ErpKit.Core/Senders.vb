Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq

Namespace AwalChat.ErpKit

    ''' <summary>
    ''' Your ERP implements this: read one document of an operation as ready fields (keys of AwalChatOperationFields).
    ''' The kit never assumes your table names.
    ''' </summary>
    Public Interface IDocumentSource
        ''' <summary>Nothing when the document does not exist.</summary>
        Function Load(operationCode As String, documentId As String) As ErpDocument
    End Interface

    ''' <summary>Result of one send.</summary>
    Public Class SendResult
        ''' <summary>sent | duplicate | failed | skipped</summary>
        Public Property Status As String
        Public Property Message As String
        Public Property Wamid As String
        Public Property CorrelationId As String
        Public Property Request As Dictionary(Of String, Object)
        ''' <summary>True when AwalChat refused the template/variables: the setting needs to be mapped again.</summary>
        Public Property TemplateChanged As Boolean

        Public Overrides Function ToString() As String
            Return Status & If(String.IsNullOrEmpty(Message), "", ": " & Message)
        End Function
    End Class

    ''' <summary>
    ''' Method 1: the one entry point the ERP calls after saving a document.
    '''   setting  = this operation's setting for the branch, else the operation's general setting, else skipped (no_setting)
    '''   document = IDocumentSource + the user's custom fields
    '''   request  = TemplateRequestBuilder (variables object, uuid = operation-document-phone)
    '''   log      = one AwalChatSendLog row per (operation, document, phone): a sent document is never sent again
    ''' </summary>
    Public Class AwalChatSender

        Private ReadOnly _repository As SettingsRepository
        Private ReadOnly _documents As IDocumentSource
        Private ReadOnly _client As AwalChatClient
        Private ReadOnly _templates As New Dictionary(Of String, TemplateInfo)(StringComparer.OrdinalIgnoreCase)

        Public Sub New(repository As SettingsRepository, documents As IDocumentSource, client As AwalChatClient)
            _repository = repository
            _documents = documents
            _client = client
        End Sub

        Public Function Send(operationCode As String, documentId As String, branchId As String, Optional recipientType As String = "customer") As SendResult
            Dim setting = SettingResolver.Resolve(_repository.LoadSettings(operationCode), operationCode, branchId, recipientType)
            If setting Is Nothing Then
                Return New SendResult With {.Status = "skipped", .Message = "no_setting: no enabled setting for " & operationCode & If(String.IsNullOrEmpty(branchId), "", " / " & branchId)}
            End If

            Dim document = _documents.Load(operationCode, documentId)
            If document Is Nothing Then Return New SendResult With {.Status = "skipped", .Message = "document_not_found: " & documentId}
            FillCustomFields(operationCode, document)

            Dim template = TemplateOf(setting)
            Dim request As Dictionary(Of String, Object)
            Try
                request = TemplateRequestBuilder.Build(template, setting, document)
            Catch ex As MappingException
                Dim failedPhone = If(PhoneNormalizer.Normalize(TryResolve(Json.GetObject(setting.Recipient, "phone"), document)), "unknown")
                _repository.SaveLog(New SendLogEntry With {.OperationCode = operationCode, .DocumentId = documentId, .BranchId = branchId, .RecipientPhone = failedPhone,
                                                           .SettingId = setting.Id, .Status = "failed", .ErrorCode = "mapping", .ErrorMessage = ex.Message})
                Return New SendResult With {.Status = "failed", .Message = ex.Message}
            End Try

            Dim phone = CStr(request("phone"))
            Dim existing = _repository.FindLog(operationCode, documentId, phone)
            If existing IsNot Nothing AndAlso (existing.Status = "sent" OrElse existing.Status = "duplicate") Then
                Return New SendResult With {.Status = "duplicate", .Message = "already sent", .Wamid = existing.Wamid, .Request = request}
            End If

            Dim entry As New SendLogEntry With {
                .OperationCode = operationCode, .DocumentId = documentId, .BranchId = branchId, .RecipientPhone = phone,
                .SettingId = setting.Id, .Method = "template", .Uuid = CStr(request("uuid")), .Status = "pending",
                .Attempts = If(existing Is Nothing, 1, existing.Attempts + 1)
            }
            _repository.SaveLog(entry)

            Dim mediaFile = If(TemplateRequestBuilder.UploadsMediaFile(setting), document.MediaFilePath, Nothing)
            Dim response = _client.SendTemplate(request, mediaFile)

            entry.HttpStatus = response.StatusCode
            entry.Wamid = response.Wamid
            entry.CorrelationId = Json.GetString(response.Data, "correlation_id")
            Dim result As New SendResult With {.Request = request, .Wamid = response.Wamid, .CorrelationId = entry.CorrelationId}
            If response.IsSuccess Then
                entry.Status = If(response.IsDuplicate, "duplicate", "sent")
                result.Status = entry.Status
            Else
                entry.Status = "failed"
                entry.ErrorCode = If(response.ErrorCode, response.StatusCode.ToString(CultureInfo.InvariantCulture))
                entry.ErrorMessage = response.ErrorMessage
                result.Status = "failed"
                result.Message = entry.ErrorMessage
                ' 422 on the template or its variables = the template changed in WhatsApp Manager: map the setting again.
                result.TemplateChanged = response.StatusCode = 422 AndAlso response.Data IsNot Nothing AndAlso
                    Json.GetObject(response.Data, "errors") IsNot Nothing AndAlso
                    Json.GetObject(response.Data, "errors").Keys.Any(Function(k) k.StartsWith("template") OrElse k.StartsWith("variables") OrElse k = "language")
            End If
            _repository.SaveLog(entry)
            Return result
        End Function

        ''' <summary>Builds the request without sending (preview / test on the setting screen).</summary>
        Public Function Preview(setting As TemplateSetting, document As ErpDocument) As Dictionary(Of String, Object)
            FillCustomFields(setting.OperationCode, document)
            Return TemplateRequestBuilder.Build(TemplateOf(setting), setting, document)
        End Function

        ''' <summary>The template of a setting: from AwalChat (cached per run), else the snapshot saved with the setting.</summary>
        Private Function TemplateOf(setting As TemplateSetting) As TemplateInfo
            Dim key = setting.TemplateName & "|" & setting.Language
            Dim cached As TemplateInfo = Nothing
            If _templates.TryGetValue(key, cached) Then Return cached
            Dim template As TemplateInfo
            Try
                template = _client.ShowTemplate(setting.TemplateName, setting.Language)
            Catch ex As InvalidOperationException
                If String.IsNullOrEmpty(setting.TemplateSnapshotJson) Then Throw
                template = TemplateInfo.FromJson(Json.ParseObject(setting.TemplateSnapshotJson))
            End Try
            _templates(key) = template
            Return template
        End Function

        ''' <summary>Values of the user's custom fields for this document (column / sql / fixed).</summary>
        Private Sub FillCustomFields(operationCode As String, document As ErpDocument)
            For Each field In _repository.LoadCustomFields(operationCode)
                If document.Custom.ContainsKey(field.Key) Then Continue For
                Dim value As String = Nothing
                Select Case field.SourceKind
                    Case "column"
                        document.Fields.TryGetValue(field.SourcePath, value)
                    Case "sql"
                        value = _repository.ReadSqlValue(field.SourcePath, document)
                    Case "fixed"
                        value = field.SourcePath
                End Select
                If value Is Nothing Then Continue For
                If Not String.IsNullOrEmpty(field.Format) AndAlso field.Format <> "text" Then
                    Dim spec As New Dictionary(Of String, Object) From {{"format", field.Format}}
                    If Not String.IsNullOrEmpty(field.FormatPattern) Then
                        spec(If(field.Format = "money", "currency", If(field.Format = "number", "decimals", "pattern"))) = field.FormatPattern
                    End If
                    value = ValueResolver.Format(value, spec)
                End If
                document.Custom(field.Key) = value
            Next
        End Sub

        Private Shared Function TryResolve(spec As Dictionary(Of String, Object), document As ErpDocument) As String
            Try
                Return ValueResolver.Resolve(spec, document)
            Catch ex As MappingException
                Return Nothing
            End Try
        End Function

    End Class

    ''' <summary>
    ''' Method 2: the template, number and mapping live in AwalChat (Settings > Integrations > ERP &amp; invoices),
    ''' one setting per operation; the ERP keeps each setting's integration_uuid (AwalChatInvoiceRoutes) and sends
    ''' only the document data. AwalChat refuses a duplicate (same phone + invoice_number + template within 24 h).
    ''' Fixed fields only: name, invoice_number, price, invoice_date, message_text, points, payment_method,
    ''' branch_ref, file_name, header_media (custom fields need method 1).
    ''' </summary>
    Public Class InvoiceSender

        Private ReadOnly _repository As SettingsRepository
        Private ReadOnly _client As AwalChatClient

        Public Sub New(repository As SettingsRepository, client As AwalChatClient)
            _repository = repository
            _client = client
        End Sub

        Public Function Send(operationCode As String, documentId As String, branchId As String, phone As String,
                             fields As Dictionary(Of String, String), Optional pdfPath As String = Nothing) As SendResult
            Dim integrationUuid = _repository.FindInvoiceRoute(operationCode, branchId)
            If integrationUuid Is Nothing Then Return New SendResult With {.Status = "skipped", .Message = "no_setting: no integration_uuid for " & operationCode}
            Dim digits = PhoneNormalizer.Normalize(phone)
            If digits Is Nothing Then Return New SendResult With {.Status = "failed", .Message = "invalid_phone"}

            Dim form As New Dictionary(Of String, String)(fields)
            form("integration_uuid") = integrationUuid
            form("phone") = digits
            If Not form.ContainsKey("invoice_number") Then form("invoice_number") = documentId

            Dim response = _client.SendInvoice(form, pdfPath)
            Dim entry As New SendLogEntry With {
                .OperationCode = operationCode, .DocumentId = documentId, .BranchId = branchId, .RecipientPhone = digits, .Method = "invoice",
                .HttpStatus = response.StatusCode, .CorrelationId = Json.GetString(response.Data, "correlation_id"), .Attempts = 1,
                .Status = If(response.IsSuccess, If(response.IsDuplicate, "duplicate", If(Json.GetBool(response.Data, "queued"), "pending", "sent")), "failed"),
                .ErrorCode = If(response.IsSuccess, Nothing, If(response.ErrorCode, response.StatusCode.ToString(CultureInfo.InvariantCulture))),
                .ErrorMessage = If(response.IsSuccess, Nothing, response.ErrorMessage)
            }
            _repository.SaveLog(entry)
            Return New SendResult With {.Status = entry.Status, .Message = entry.ErrorMessage, .CorrelationId = entry.CorrelationId}
        End Function

        ''' <summary>The current state of a queued invoice (GET /invoice-message/{correlation_id}); updates the log.</summary>
        Public Function Refresh(entry As SendLogEntry) As String
            If String.IsNullOrEmpty(entry.CorrelationId) Then Return entry.Status
            Dim response = _client.GetInvoiceStatus(entry.CorrelationId)
            Dim data = Json.GetObject(response.Data, "data")
            If data Is Nothing Then Return entry.Status
            Dim state = Json.GetString(data, "state")
            entry.Wamid = Json.GetString(data, "wamid")
            entry.Status = If(state = "sent" OrElse state = "delivered" OrElse state = "read", "sent", If(state = "failed" OrElse state = "refused", "failed", "pending"))
            entry.ErrorCode = If(Json.GetString(data, "refusal_code"), Json.GetString(data, "error_code"))
            entry.ErrorMessage = Json.GetString(data, "error_message")
            _repository.SaveLog(entry)
            Return state
        End Function

    End Class

End Namespace
