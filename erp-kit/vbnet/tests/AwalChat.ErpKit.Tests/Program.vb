Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports AwalChat.ErpKit

''' <summary>
''' Offline tests of the kit (no database, no network):
'''   AwalChat.ErpKit.Tests.exe [path to examples\template-types.json]
''' Every template type of the kit is built from its saved setting and document and compared with the
''' expected request in template-types.json (the same file the Postman collection and the docs are made from).
''' </summary>
Module Program

    Private _failed As Integer
    Private _passed As Integer

    Function Main(args As String()) As Integer
        Console.OutputEncoding = System.Text.Encoding.UTF8
        If args.Length > 0 AndAlso args(0) = "--live" Then Return LiveReadOnly()
        Dim path = If(args.Length > 0, args(0), IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..\..\..\..\..\examples\template-types.json"))
        If Not File.Exists(path) Then
            Console.WriteLine("template-types.json not found: " & path)
            Return 2
        End If
        Dim examples = Json.GetList(Json.ParseObject(File.ReadAllText(path, System.Text.Encoding.UTF8)), "types")

        For Each item In examples
            Dim example = Json.AsObject(item)
            TemplateTypeBuildsTheExpectedRequest(example)
            ScreenComposesTheSameSetting(example)
        Next
        AuthenticationShowsOneCodeField()
        SettingResolverPicksBranchThenGeneral()
        PhoneNumbersAreNormalized()
        ValuesAreFormatted()
        MissingValueIsRefused()
        HmacSignatureMatchesTheServer()
        WebhookSignatureIsVerified()

        Console.WriteLine()
        Console.WriteLine(_passed.ToString() & " passed, " & _failed.ToString() & " failed")
        Return If(_failed = 0, 0, 1)
    End Function

    ''' <summary>
    ''' Read-only check against a real AwalChat (nothing is sent). Values come from environment variables, never the
    ''' command line: AWALCHAT_BASE_URL, and AWALCHAT_API_KEY or AWALCHAT_DOMAIN + AWALCHAT_CLIENT_ID + AWALCHAT_HMAC_SECRET.
    ''' </summary>
    Private Function LiveReadOnly() As Integer
        Dim options As New AwalChatOptions With {.BaseUrl = If(Environment.GetEnvironmentVariable("AWALCHAT_BASE_URL"), "https://api.awalchat.com/api/developer")}
        If Not String.IsNullOrEmpty(Environment.GetEnvironmentVariable("AWALCHAT_API_KEY")) Then
            options.Mode = AuthMode.ApiKey
            options.ApiKey = Environment.GetEnvironmentVariable("AWALCHAT_API_KEY")
        Else
            options.Mode = AuthMode.Hmac
            options.Domain = Environment.GetEnvironmentVariable("AWALCHAT_DOMAIN")
            options.ClientId = Environment.GetEnvironmentVariable("AWALCHAT_CLIENT_ID")
            options.HmacSecret = Environment.GetEnvironmentVariable("AWALCHAT_HMAC_SECRET")
        End If
        Dim client As New AwalChatClient(options)
        Try
            Dim lines = client.ListWhatsAppNumbers()
            Check("live: WhatsApp numbers (" & options.Mode.ToString() & ")", lines.Count > 0, "no number")
            Dim templates = client.ListTemplates()
            Check("live: approved templates with account and numbers", templates.Count > 0 AndAlso templates.All(Function(t) t.Status = "APPROVED"), templates.Count.ToString())
            Dim sendable = templates.Where(Function(t) t.CanSend).ToList()
            Console.WriteLine("      " & templates.Count.ToString() & " approved, " & sendable.Count.ToString() & " sendable from this workspace's numbers")
            For Each t In sendable.Take(5)
                Console.WriteLine("      " & t.DisplayText)
            Next
            If sendable.Count > 0 Then
                Dim byLine = client.ListTemplates(sendable(0).Lines(0).PhoneNumberId)
                Check("live: filter by phone_number_id", byLine.Count > 0 AndAlso byLine.All(Function(t) t.AccountName = sendable(0).AccountName))
                Dim shown = client.ShowTemplate(sendable(0).Name, sendable(0).Language)
                Check("live: show one template", shown.Name = sendable(0).Name AndAlso shown.Lines.Count > 0)
                Dim auth = sendable.FirstOrDefault(Function(t) t.IsAuthentication)
                If auth IsNot Nothing Then
                    Check("live: authentication lists the code once", auth.Buttons.Count = 0 AndAlso auth.Body.Count = 1)
                End If
            End If
            Dim foreign = client.Send("GET", "v2/templates?phone_number_id=000000000", Nothing, Nothing, Nothing)
            Check("live: a number of another workspace is refused", foreign.StatusCode = 422 AndAlso foreign.ErrorCode = "unknown_phone_number_id", foreign.Body)
        Catch ex As Exception
            Check("live", False, ex.Message)
        End Try
        Console.WriteLine(_passed.ToString() & " passed, " & _failed.ToString() & " failed")
        Return If(_failed = 0, 0, 1)
    End Function

    Private Sub Check(name As String, ok As Boolean, Optional detail As String = Nothing)
        If ok Then
            _passed += 1
            Console.WriteLine("PASS  " & name)
        Else
            _failed += 1
            Console.WriteLine("FAIL  " & name & If(detail Is Nothing, "", Environment.NewLine & "      " & detail))
        End If
    End Sub

    Private Function DocumentOf(example As Dictionary(Of String, Object)) As ErpDocument
        Dim raw = Json.GetObject(example, "document")
        Dim document As New ErpDocument With {.Id = Json.GetString(raw, "id")}
        For Each pair In Json.GetObject(raw, "fields")
            document.Fields(pair.Key) = Convert.ToString(pair.Value, Globalization.CultureInfo.InvariantCulture)
        Next
        For Each pair In Json.GetObject(raw, "custom")
            document.Custom(pair.Key) = Convert.ToString(pair.Value, Globalization.CultureInfo.InvariantCulture)
        Next
        Return document
    End Function

    Private Sub TemplateTypeBuildsTheExpectedRequest(example As Dictionary(Of String, Object))
        Dim id = Json.GetString(example, "id")
        Try
            Dim template = TemplateInfo.FromJson(Json.GetObject(example, "listed"))
            Dim setting = TemplateSetting.FromJson(Json.GetObject(example, "setting"))
            Dim built = TemplateRequestBuilder.Build(template, setting, DocumentOf(example))
            Dim expected = Json.Canonical(Json.GetObject(example, "expected_request"))
            Dim actual = Json.Canonical(built)
            Check(id & ": request", expected = actual, "expected " & expected & Environment.NewLine & "      actual   " & actual)

            Dim screenRows = TemplateFieldBuilder.Fields(template, setting.RecipientType).Where(Function(f) f.Part <> "recipient").Count()
            Dim expectedRows = Json.GetList(example, "setup_fields").Count
            Check(id & ": screen fields", screenRows = expectedRows, "expected " & expectedRows.ToString() & " rows, got " & screenRows.ToString())
        Catch ex As Exception
            Check(id & ": request", False, ex.GetType().Name & ": " & ex.Message)
        End Try
    End Sub

    ''' <summary>The choices of the setting screen (one per row) compose a setting that builds the same request.</summary>
    Private Sub ScreenComposesTheSameSetting(example As Dictionary(Of String, Object))
        Dim id = Json.GetString(example, "id")
        Try
            Dim template = TemplateInfo.FromJson(Json.GetObject(example, "listed"))
            Dim saved = TemplateSetting.FromJson(Json.GetObject(example, "setting"))
            Dim mediaMode As String = Nothing
            Dim choices = MappingComposer.Decompose(saved, mediaMode)

            Dim composed As New TemplateSetting With {.OperationCode = saved.OperationCode, .RecipientType = saved.RecipientType,
                                                      .PhoneNumberId = saved.PhoneNumberId, .DeliveryMode = saved.DeliveryMode}
            MappingComposer.Compose(template, TemplateFieldBuilder.Fields(template, saved.RecipientType), choices, mediaMode, composed)
            Dim built = TemplateRequestBuilder.Build(template, composed, DocumentOf(example))
            Dim expected = Json.Canonical(Json.GetObject(example, "expected_request"))
            Check(id & ": screen → saved setting → same request", expected = Json.Canonical(built), Json.Canonical(built))
        Catch ex As Exception
            Check(id & ": screen → saved setting → same request", False, ex.GetType().Name & ": " & ex.Message)
        End Try
    End Sub

    Private Sub AuthenticationShowsOneCodeField()
        ' Even if a server lists the code button, the screen shows one code field and the request carries it once.
        Dim template = TemplateInfo.FromJson(Json.ParseObject(
            "{""name"":""login_otp"",""language"":""ar"",""category"":""AUTHENTICATION"",""parameter_format"":""POSITIONAL""," &
            """variables"":{""header"":null,""body"":[{""index"":1,""data_type"":""number""}],""buttons"":[{""type"":""URL"",""index"":0,""param_index"":1}]}}"))
        Dim rows = TemplateFieldBuilder.Fields(template, "customer").Where(Function(f) f.Part <> "recipient").ToList()
        Check("authentication: one field (the code)", rows.Count = 1 AndAlso rows(0).Label = "رمز التحقق")

        Dim setting = TemplateSetting.FromJson(Json.ParseObject(
            "{""operation_code"":""login_otp"",""phone_number_id"":""PNID"",""recipient"":{""phone"":{""source"":""field"",""key"":""p""}}," &
            """mapping"":{""header"":null,""body"":[{""index"":1,""source"":""field"",""key"":""otp""}],""buttons"":[]}}"))
        Dim document As New ErpDocument With {.Id = "S1"}
        document.Fields("p") = "+966 50 000 0001"
        document.Fields("otp") = "482913"
        Dim request = TemplateRequestBuilder.Build(template, setting, document)
        Dim variables = Json.GetObject(request, "variables")
        Check("authentication: code once, no button in the request", Not variables.ContainsKey("buttons") AndAlso Json.Canonical(variables) = "{""body"":[{""index"":1,""value"":""482913""}]}")
    End Sub

    Private Sub SettingResolverPicksBranchThenGeneral()
        Dim general As New TemplateSetting With {.Id = 1, .OperationCode = "sales_invoice", .RecipientType = "customer"}
        Dim jeddah As New TemplateSetting With {.Id = 2, .OperationCode = "sales_invoice", .BranchId = "BR-JEDDAH", .RecipientType = "customer"}
        Dim offRiyadh As New TemplateSetting With {.Id = 3, .OperationCode = "sales_invoice", .BranchId = "BR-RIYADH", .RecipientType = "customer", .IsEnabled = False}
        Dim staff As New TemplateSetting With {.Id = 4, .OperationCode = "sales_invoice", .RecipientType = "employee"}
        Dim receipt As New TemplateSetting With {.Id = 5, .OperationCode = "receipt_voucher", .RecipientType = "customer"}
        Dim all = New List(Of TemplateSetting) From {general, jeddah, offRiyadh, staff, receipt}

        Check("setting: the branch's own setting first", SettingResolver.Resolve(all, "sales_invoice", "BR-JEDDAH", "customer") Is jeddah)
        Check("setting: else the operation's general setting", SettingResolver.Resolve(all, "sales_invoice", "BR-DAMMAM", "customer") Is general)
        Check("setting: a disabled branch setting falls back to general", SettingResolver.Resolve(all, "sales_invoice", "BR-RIYADH", "customer") Is general)
        Check("setting: each operation and recipient has its own", SettingResolver.Resolve(all, "sales_invoice", Nothing, "employee") Is staff AndAlso SettingResolver.Resolve(all, "receipt_voucher", "BR-JEDDAH", "customer") Is receipt)
        Check("setting: none = nothing is sent", SettingResolver.Resolve(all, "payment_voucher", Nothing, "customer") Is Nothing)
    End Sub

    Private Sub PhoneNumbersAreNormalized()
        Check("phone: + and spaces removed", PhoneNormalizer.Normalize("+966 50 000 0001") = "966500000001")
        Check("phone: leading 00 removed", PhoneNormalizer.Normalize("00966500000001") = "966500000001")
        Check("phone: too short refused", PhoneNormalizer.Normalize("12345") Is Nothing)
    End Sub

    Private Sub ValuesAreFormatted()
        Dim spec = Function(text As String) Json.ParseObject(text)
        Check("format: money", ValueResolver.Format("12450.5", spec("{""format"":""money"",""currency"":""SAR""}")) = "12,450.50 SAR")
        Check("format: number", ValueResolver.Format("3.456", spec("{""format"":""number"",""decimals"":2}")) = "3.46")
        Check("format: date", ValueResolver.Format("2026-12-28T10:00:00", spec("{""format"":""date"",""pattern"":""dd/MM/yyyy""}")) = "28/12/2026")
        Check("format: template", ValueResolver.Format("INV-9", spec("{""format"":""template"",""pattern"":""Invoice-{value}.pdf""}")) = "Invoice-INV-9.pdf")
    End Sub

    Private Sub MissingValueIsRefused()
        Dim document As New ErpDocument With {.Id = "D1"}
        Dim refused = False
        Try
            ValueResolver.Resolve(Json.ParseObject("{""source"":""field"",""key"":""customer_name""}"), document)
        Catch ex As MappingException
            refused = True
        End Try
        Check("mapping: a missing value is refused before sending", refused)
    End Sub

    Private Sub HmacSignatureMatchesTheServer()
        ' Same vector as the server: hash_hmac('sha256', "{domain}|{clientId}|{timestamp}", secret)
        Dim signature = Signatures.RequestSignature("erp.example.com", "8b1f2c3d-0000-4000-8000-00000000abcd", "1767225600", "test-secret")
        Check("hmac: X-Awal-Signature-256", signature = "895dd1bb34b58cca6e867e2afca3b5b101006c37c241dacea82bac2a6ba30662", signature)
    End Sub

    Private Sub WebhookSignatureIsVerified()
        Dim body = "{""event"":""message.status_changed""}"
        Dim header = "v1=139e2680593dd9ca78de27697bf754909a819a775e15893688abb890571a885b"
        Check("webhook: valid signature", Signatures.VerifyWebhook("whsec-test", "1767225600", body, header, 0))
        Check("webhook: changed body refused", Not Signatures.VerifyWebhook("whsec-test", "1767225600", body & " ", header, 0))
        Check("webhook: old timestamp refused", Not Signatures.VerifyWebhook("whsec-test", "1767225600", body, header, 300))
    End Sub

End Module
