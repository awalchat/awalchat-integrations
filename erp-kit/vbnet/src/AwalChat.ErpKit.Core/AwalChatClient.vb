Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Text
Imports System.Threading

Namespace AwalChat.ErpKit

    ''' <summary>What the API answered.</summary>
    Public Class ApiResponse
        Public Property StatusCode As Integer
        Public Property Body As String
        Public Property Data As Dictionary(Of String, Object)
        ''' <summary>Network error (no HTTP answer).</summary>
        Public Property NetworkError As String

        Public ReadOnly Property IsSuccess As Boolean
            Get
                Return StatusCode >= 200 AndAlso StatusCode < 300 AndAlso Json.GetBool(Data, "status")
            End Get
        End Property

        ''' <summary>Machine-readable code when the API gives one (unknown_phone_number_id, conflict, key_invalid...).</summary>
        Public ReadOnly Property ErrorCode As String
            Get
                Return Json.GetString(Data, "code")
            End Get
        End Property

        Public ReadOnly Property ErrorMessage As String
            Get
                If NetworkError IsNot Nothing Then Return NetworkError
                Dim message = If(Json.GetString(Data, "message"), Json.GetString(Data, "msg"))
                Dim errors = Json.GetObject(Data, "errors")
                If errors IsNot Nothing AndAlso errors.Count > 0 Then
                    Dim details = errors.Select(Function(e) e.Key & ": " & String.Join(" ", Json.AsList(e.Value).Select(Function(v) Convert.ToString(v, CultureInfo.InvariantCulture))))
                    message = If(message, "") & " (" & String.Join("; ", details) & ")"
                End If
                Return message
            End Get
        End Property

        ''' <summary>200 duplicate:true = the same uuid was already sent; nothing was sent again.</summary>
        Public ReadOnly Property IsDuplicate As Boolean
            Get
                Return Json.GetBool(Data, "duplicate")
            End Get
        End Property

        ''' <summary>wamid of the WhatsApp message (message.messageId).</summary>
        Public ReadOnly Property Wamid As String
            Get
                Return Json.GetString(Json.GetObject(Data, "message"), "messageId")
            End Get
        End Property

        ''' <summary>429, 5xx and network errors may be retried (with the same uuid); other errors will not change.</summary>
        Public ReadOnly Property IsRetryable As Boolean
            Get
                Return NetworkError IsNot Nothing OrElse StatusCode = 429 OrElse StatusCode = 409 OrElse StatusCode >= 500
            End Get
        End Property
    End Class

    ''' <summary>
    ''' AwalChat developer API client (synchronous, HttpWebRequest, .NET Framework 4.x).
    ''' Authentication: AuthMode.ApiKey (X-Awal-Api-Key: awk_...) or AuthMode.Hmac (workspace signing key).
    ''' </summary>
    Public Class AwalChatClient

        Private ReadOnly _options As AwalChatOptions

        Public Sub New(options As AwalChatOptions)
            _options = options
            ' AwalChat accepts TLS 1.2+ only; old .NET Framework defaults may still offer TLS 1.0.
            ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol Or SecurityProtocolType.Tls12
        End Sub

        ' ------------------------------------------------------------------ endpoints

        ''' <summary>GET /accounts?platform=whatsapp — the workspace's WhatsApp numbers (scope accounts:read).</summary>
        Public Function ListWhatsAppNumbers() As List(Of LineInfo)
            Dim response = Send("GET", "accounts?platform=whatsapp", Nothing, Nothing, Nothing)
            EnsureSuccess(response)
            Return Json.GetList(response.Data, "data").Select(Function(x) LineInfo.FromJson(Json.AsObject(x))).ToList()
        End Function

        ''' <summary>
        ''' GET /v2/templates?status=APPROVED&amp;limit=-1 — approved templates with their account and numbers (scope templates:read).
        ''' phoneNumberId: only the templates that number can send.
        ''' </summary>
        Public Function ListTemplates(Optional phoneNumberId As String = Nothing) As List(Of TemplateInfo)
            Dim path = "v2/templates?status=APPROVED&limit=-1"
            If Not String.IsNullOrEmpty(phoneNumberId) Then path &= "&phone_number_id=" & Uri.EscapeDataString(phoneNumberId)
            Dim response = Send("GET", path, Nothing, Nothing, Nothing)
            EnsureSuccess(response)
            Return Json.GetList(response.Data, "data").Select(Function(x) TemplateInfo.FromJson(Json.AsObject(x))).ToList()
        End Function

        ''' <summary>GET /v2/templates/show — one template; also lists a LOCATION header (the list shows it as null).</summary>
        Public Function ShowTemplate(name As String, language As String) As TemplateInfo
            Dim response = Send("GET", "v2/templates/show?name=" & Uri.EscapeDataString(name) & "&language=" & Uri.EscapeDataString(language), Nothing, Nothing, Nothing)
            EnsureSuccess(response)
            Return TemplateInfo.FromJson(Json.GetObject(response.Data, "data"))
        End Function

        ''' <summary>
        ''' POST /v2/w/message/template (scope messages:send). The request holds "uuid": a retry with the same uuid
        ''' answers duplicate:true instead of sending twice. mediaFilePath: upload the media header (multipart).
        ''' </summary>
        Public Function SendTemplate(request As Dictionary(Of String, Object), Optional mediaFilePath As String = Nothing) As ApiResponse
            If String.IsNullOrEmpty(mediaFilePath) Then
                Return Send("POST", "v2/w/message/template", Json.Serialize(request), Nothing, Nothing)
            End If
            ' multipart: scalar fields as text, variables as JSON text, the file as header_media.
            Dim fields As New Dictionary(Of String, String)()
            For Each pair In request
                fields(pair.Key) = If(TypeOf pair.Value Is String, CStr(pair.Value), Json.Serialize(pair.Value))
            Next
            Return Send("POST", "v2/w/message/template", Nothing, fields, New KeyValuePair(Of String, String)("header_media", mediaFilePath))
        End Function

        ''' <summary>POST /invoice-message (method 2, scope invoices:send): fields + optional PDF (header_media).</summary>
        Public Function SendInvoice(fields As Dictionary(Of String, String), Optional pdfPath As String = Nothing) As ApiResponse
            Dim file As KeyValuePair(Of String, String)? = Nothing
            If Not String.IsNullOrEmpty(pdfPath) Then file = New KeyValuePair(Of String, String)("header_media", pdfPath)
            Return Send("POST", "invoice-message", Nothing, fields, file)
        End Function

        ''' <summary>GET /invoice-message/{correlation_id} — state of an invoice send.</summary>
        Public Function GetInvoiceStatus(correlationId As String) As ApiResponse
            Return Send("GET", "invoice-message/" & Uri.EscapeDataString(correlationId), Nothing, Nothing, Nothing)
        End Function

        ' ------------------------------------------------------------------ transport

        Private Shared Sub EnsureSuccess(response As ApiResponse)
            If Not response.IsSuccess Then
                Throw New InvalidOperationException("AwalChat " & response.StatusCode.ToString(CultureInfo.InvariantCulture) & ": " & response.ErrorMessage)
            End If
        End Sub

        ''' <summary>Sends with retries for 429 / 409 / 5xx / network errors (1s, 2s, 4s...).</summary>
        Public Function Send(method As String, path As String, jsonBody As String, formFields As Dictionary(Of String, String), file As KeyValuePair(Of String, String)?) As ApiResponse
            Dim response As ApiResponse = Nothing
            For attempt = 1 To Math.Max(1, _options.MaxAttempts)
                response = SendOnce(method, path, jsonBody, formFields, file)
                If Not response.IsRetryable OrElse attempt = _options.MaxAttempts Then Exit For
                Thread.Sleep(CInt(1000 * Math.Pow(2, attempt - 1)))
            Next
            Return response
        End Function

        Private Function SendOnce(method As String, path As String, jsonBody As String, formFields As Dictionary(Of String, String), file As KeyValuePair(Of String, String)?) As ApiResponse
            Dim url = _options.BaseUrl.TrimEnd("/"c) & "/" & path.TrimStart("/"c)
            Dim http = DirectCast(WebRequest.Create(url), HttpWebRequest)
            http.Method = method
            http.Accept = "application/json"
            http.Timeout = _options.TimeoutSeconds * 1000
            http.ReadWriteTimeout = _options.TimeoutSeconds * 1000
            AddAuthHeaders(http)

            Try
                If jsonBody IsNot Nothing Then
                    Dim bytes = Encoding.UTF8.GetBytes(jsonBody)
                    http.ContentType = "application/json; charset=utf-8"
                    http.ContentLength = bytes.Length
                    Using stream = http.GetRequestStream()
                        stream.Write(bytes, 0, bytes.Length)
                    End Using
                ElseIf formFields IsNot Nothing Then
                    WriteMultipart(http, formFields, file)
                End If

                Using answer = DirectCast(http.GetResponse(), HttpWebResponse)
                    Return Read(answer)
                End Using
            Catch ex As WebException
                Dim answer = TryCast(ex.Response, HttpWebResponse)
                If answer IsNot Nothing Then
                    Using answer
                        Return Read(answer)
                    End Using
                End If
                Return New ApiResponse With {.StatusCode = 0, .NetworkError = ex.Message}
            End Try
        End Function

        Private Sub AddAuthHeaders(http As HttpWebRequest)
            If _options.Mode = AuthMode.ApiKey Then
                If String.IsNullOrEmpty(_options.ApiKey) Then Throw New InvalidOperationException("Set the API key (awk_...).")
                http.Headers("X-Awal-Api-Key") = _options.ApiKey
                Return
            End If
            If String.IsNullOrEmpty(_options.Domain) OrElse String.IsNullOrEmpty(_options.ClientId) OrElse String.IsNullOrEmpty(_options.HmacSecret) Then
                Throw New InvalidOperationException("Set Domain, Client ID and HMAC secret.")
            End If
            Dim timestamp = Signatures.UnixNow().ToString(CultureInfo.InvariantCulture)
            http.Headers("X-Domain") = _options.Domain
            http.Headers("X-Client-ID") = _options.ClientId
            http.Headers("X-Timestamp") = timestamp
            http.Headers("X-Awal-Signature-256") = Signatures.RequestSignature(_options.Domain, _options.ClientId, timestamp, _options.HmacSecret)
        End Sub

        Private Shared Sub WriteMultipart(http As HttpWebRequest, fields As Dictionary(Of String, String), file As KeyValuePair(Of String, String)?)
            Dim boundary = "----AwalChatErpKit" & Guid.NewGuid().ToString("N")
            http.ContentType = "multipart/form-data; boundary=" & boundary
            Using body As New MemoryStream()
                Dim write = Sub(text As String)
                                Dim bytes = Encoding.UTF8.GetBytes(text)
                                body.Write(bytes, 0, bytes.Length)
                            End Sub
                For Each pair In fields
                    If pair.Value Is Nothing Then Continue For
                    write("--" & boundary & vbCrLf & "Content-Disposition: form-data; name=""" & pair.Key & """" & vbCrLf & vbCrLf & pair.Value & vbCrLf)
                Next
                If file.HasValue Then
                    Dim fileName = Path.GetFileName(file.Value.Value)
                    write("--" & boundary & vbCrLf & "Content-Disposition: form-data; name=""" & file.Value.Key & """; filename=""" & fileName & """" & vbCrLf &
                          "Content-Type: " & MimeOf(fileName) & vbCrLf & vbCrLf)
                    Dim content = IO.File.ReadAllBytes(file.Value.Value)
                    body.Write(content, 0, content.Length)
                    write(vbCrLf)
                End If
                write("--" & boundary & "--" & vbCrLf)
                http.ContentLength = body.Length
                Using stream = http.GetRequestStream()
                    body.WriteTo(stream)
                End Using
            End Using
        End Sub

        Private Shared Function MimeOf(fileName As String) As String
            Select Case Path.GetExtension(fileName).ToLowerInvariant()
                Case ".pdf" : Return "application/pdf"
                Case ".jpg", ".jpeg" : Return "image/jpeg"
                Case ".png" : Return "image/png"
                Case ".mp4" : Return "video/mp4"
                Case Else : Return "application/octet-stream"
            End Select
        End Function

        Private Shared Function Read(answer As HttpWebResponse) As ApiResponse
            Dim text As String
            Using reader As New StreamReader(answer.GetResponseStream(), Encoding.UTF8)
                text = reader.ReadToEnd()
            End Using
            Dim data As Dictionary(Of String, Object) = Nothing
            Try
                data = Json.ParseObject(text)
            Catch
                data = Nothing
            End Try
            Return New ApiResponse With {.StatusCode = CInt(answer.StatusCode), .Body = text, .Data = data}
        End Function

    End Class

End Namespace
