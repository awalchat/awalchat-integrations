Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.RegularExpressions

Namespace AwalChat.ErpKit

    ''' <summary>International phone digits for the API: no +, no 00, no spaces; 8 to 15 digits, else Nothing.</summary>
    Public NotInheritable Class PhoneNormalizer
        Private Sub New()
        End Sub

        Public Shared Function Normalize(raw As String) As String
            If raw Is Nothing Then Return Nothing
            Dim digits = Regex.Replace(raw, "\D", "")
            If digits.StartsWith("00") Then digits = digits.Substring(2)
            If digits.Length < 8 OrElse digits.Length > 15 Then Return Nothing
            Return digits
        End Function
    End Class

    ''' <summary>
    ''' Picks the setting of a send: the operation's setting for this branch, else the operation's general setting
    ''' (BranchId = Nothing), else Nothing (nothing is sent; the log says no_setting). Disabled settings are skipped.
    ''' </summary>
    Public NotInheritable Class SettingResolver
        Private Sub New()
        End Sub

        Public Shared Function Resolve(settings As IEnumerable(Of TemplateSetting), operationCode As String, branchId As String, recipientType As String) As TemplateSetting
            Dim candidates = settings.Where(Function(s) s.IsEnabled _
                AndAlso String.Equals(s.OperationCode, operationCode, StringComparison.OrdinalIgnoreCase) _
                AndAlso String.Equals(s.RecipientType, recipientType, StringComparison.OrdinalIgnoreCase)).ToList()

            If Not String.IsNullOrEmpty(branchId) Then
                Dim forBranch = candidates.FirstOrDefault(Function(s) String.Equals(s.BranchId, branchId, StringComparison.OrdinalIgnoreCase))
                If forBranch IsNot Nothing Then Return forBranch
            End If
            Return candidates.FirstOrDefault(Function(s) String.IsNullOrEmpty(s.BranchId))
        End Function
    End Class

    ''' <summary>Hex HMAC-SHA256 signatures (workspace HMAC key and webhooks).</summary>
    Public NotInheritable Class Signatures
        Private Sub New()
        End Sub

        Public Shared Function HmacHex(secret As String, message As String) As String
            Using hmac As New HMACSHA256(Encoding.UTF8.GetBytes(secret))
                Dim hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(message))
                Dim sb As New StringBuilder(hash.Length * 2)
                For Each b In hash
                    sb.Append(b.ToString("x2", CultureInfo.InvariantCulture))
                Next
                Return sb.ToString()
            End Using
        End Function

        ''' <summary>X-Awal-Signature-256 of the workspace HMAC key: HMAC_SHA256("{domain}|{clientId}|{timestamp}", secret).</summary>
        Public Shared Function RequestSignature(domain As String, clientId As String, timestamp As String, secret As String) As String
            Return HmacHex(secret, domain & "|" & clientId & "|" & timestamp)
        End Function

        ''' <summary>
        ''' Checks an AwalChat webhook: X-Awal-Webhook-Signature = "v1=" + HMAC_SHA256(secret, timestamp + "." + rawBody).
        ''' Use the raw body exactly as received, and drop repeats by X-Awal-Webhook-Id.
        ''' </summary>
        Public Shared Function VerifyWebhook(secret As String, timestamp As String, rawBody As String, signatureHeader As String, Optional maxAgeSeconds As Integer = 300) As Boolean
            If String.IsNullOrEmpty(secret) OrElse String.IsNullOrEmpty(signatureHeader) OrElse String.IsNullOrEmpty(timestamp) Then Return False
            Dim ts As Long
            If Not Long.TryParse(timestamp, NumberStyles.Integer, CultureInfo.InvariantCulture, ts) Then Return False
            If maxAgeSeconds > 0 AndAlso Math.Abs(UnixNow() - ts) > maxAgeSeconds Then Return False
            Dim expected = "v1=" & HmacHex(secret, timestamp & "." & rawBody)
            Return FixedTimeEquals(expected, signatureHeader.Trim())
        End Function

        Public Shared Function UnixNow() As Long
            Return CLng(Math.Floor((DateTime.UtcNow - New DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds))
        End Function

        Private Shared Function FixedTimeEquals(a As String, b As String) As Boolean
            If a.Length <> b.Length Then Return False
            Dim diff = 0
            For i = 0 To a.Length - 1
                diff = diff Or (AscW(a(i)) Xor AscW(b(i)))
            Next
            Return diff = 0
        End Function
    End Class

    ''' <summary>The message text with the document's values in place of {{1}} / {{name}} (preview on the setting screen).</summary>
    Public NotInheritable Class TemplatePreview
        Private Sub New()
        End Sub

        Public Shared Function Render(template As TemplateInfo, request As Dictionary(Of String, Object)) As String
            Dim text = If(template.MessageText, "")
            Dim variables = Json.GetObject(request, "variables")
            Dim header = Json.GetObject(variables, "header")
            Dim lines = text.Split(New String() {vbLf}, StringSplitOptions.None).ToList()

            ' The first line of message_text is the text header when the template has one.
            If header IsNot Nothing AndAlso UCase(Json.GetString(header, "type")) = "TEXT" AndAlso lines.Count > 0 Then
                lines(0) = Regex.Replace(lines(0), "\{\{[^}]+\}\}", Json.GetString(header, "value"))
            End If
            Dim body = String.Join(vbLf, lines.Skip(If(header IsNot Nothing AndAlso UCase(Json.GetString(header, "type")) = "TEXT", 1, 0)))
            For Each item In Json.GetList(variables, "body")
                Dim obj = Json.AsObject(item)
                Dim key = If(Json.GetString(obj, "name"), Json.GetString(obj, "index"))
                body = body.Replace("{{" & key & "}}", Json.GetString(obj, "value"))
            Next
            If header IsNot Nothing AndAlso UCase(Json.GetString(header, "type")) = "TEXT" Then body = lines(0) & vbLf & body
            Return body
        End Function
    End Class

    ''' <summary>
    ''' Turns the choices of the setting screen into the saved JSON (Recipient + Mapping), the same shape the builder reads.
    ''' </summary>
    Public NotInheritable Class MappingComposer
        Private Sub New()
        End Sub

        ''' <summary>A source spec: source = field | custom | fixed.</summary>
        Public Shared Function Spec(source As String, keyOrValue As String, Optional format As String = Nothing, Optional pattern As String = Nothing, Optional currency As String = Nothing) As Dictionary(Of String, Object)
            Dim d As New Dictionary(Of String, Object)()
            d("source") = source
            If source = "fixed" Then d("value") = keyOrValue Else d("key") = keyOrValue
            If Not String.IsNullOrEmpty(format) AndAlso format <> "text" Then d("format") = format
            If Not String.IsNullOrEmpty(pattern) Then d("pattern") = pattern
            If Not String.IsNullOrEmpty(currency) Then d("currency") = currency
            Return d
        End Function

        ''' <summary>
        ''' The reverse of Compose: the screen choices ("part:key" → spec) of a saved setting, to fill the editor.
        ''' mediaMode returns "url" or "file".
        ''' </summary>
        Public Shared Function Decompose(setting As TemplateSetting, ByRef mediaMode As String) As Dictionary(Of String, Dictionary(Of String, Object))
            Dim choices As New Dictionary(Of String, Dictionary(Of String, Object))()
            mediaMode = "url"
            Dim strip = Function(spec As Dictionary(Of String, Object)) As Dictionary(Of String, Object)
                            Dim copy As New Dictionary(Of String, Object)()
                            For Each pair In spec
                                Select Case pair.Key
                                    Case "source", "key", "value", "format", "pattern", "currency", "decimals"
                                        copy(pair.Key) = pair.Value
                                End Select
                            Next
                            Return copy
                        End Function

            For Each part In New String() {"phone", "name"}
                Dim spec = Json.GetObject(setting.Recipient, part)
                If spec IsNot Nothing Then choices("recipient:" & part) = spec
            Next
            Dim header = Json.GetObject(setting.Mapping, "header")
            If header IsNot Nothing Then
                Select Case UCase(Json.GetString(header, "type"))
                    Case "TEXT"
                        choices("header:text") = strip(header)
                    Case "LOCATION"
                        For Each pair In Json.GetObject(header, "location")
                            choices("header:" & pair.Key) = Json.AsObject(pair.Value)
                        Next
                    Case Else
                        If Json.GetString(header, "media") = "file" Then
                            ' The file comes from the document (ErpDocument.MediaFilePath) at send time.
                            mediaMode = "file"
                            choices("header:media") = New Dictionary(Of String, Object) From {{"source", "file"}}
                        Else
                            choices("header:media") = strip(header)
                        End If
                        If Json.GetObject(header, "filename") IsNot Nothing Then choices("header:filename") = Json.GetObject(header, "filename")
                End Select
            End If
            For Each item In Json.GetList(setting.Mapping, "body")
                Dim spec = Json.AsObject(item)
                choices("body:" & If(Json.GetString(spec, "name"), Json.GetString(spec, "index"))) = strip(spec)
            Next
            For Each item In Json.GetList(setting.Mapping, "buttons")
                Dim spec = Json.AsObject(item)
                If UCase(Json.GetString(spec, "type")) = "FLOW" Then
                    For Each d In Json.GetList(spec, "data")
                        choices("buttons:FLOW#" & Json.GetString(spec, "index") & ":" & Json.GetString(Json.AsObject(d), "name")) = strip(Json.AsObject(d))
                    Next
                Else
                    choices("buttons:" & UCase(Json.GetString(spec, "type")) & "#" & Json.GetString(spec, "index")) = strip(spec)
                End If
            Next
            Return choices
        End Function

        ''' <param name="choices">MappingField.Key per part ("header:media", "body:1", "buttons:URL#0", "recipient:phone"...) → spec (Nothing = not mapped)</param>
        ''' <param name="mediaMode">"url" or "file" for a media header</param>
        Public Shared Sub Compose(template As TemplateInfo, fields As IEnumerable(Of MappingField), choices As Dictionary(Of String, Dictionary(Of String, Object)), mediaMode As String, setting As TemplateSetting)
            Dim pick = Function(f As MappingField) As Dictionary(Of String, Object)
                           Dim value As Dictionary(Of String, Object) = Nothing
                           choices.TryGetValue(f.Part & ":" & f.Key, value)
                           Return value
                       End Function

            Dim recipient As New Dictionary(Of String, Object)()
            Dim mapping As New Dictionary(Of String, Object)()
            Dim header As Dictionary(Of String, Object) = Nothing
            Dim location As Dictionary(Of String, Object) = Nothing
            Dim body As New List(Of Object)()
            Dim buttons As New List(Of Object)()
            Dim flows As New Dictionary(Of String, Dictionary(Of String, Object))()

            For Each f In fields
                Dim chosen = pick(f)
                If chosen Is Nothing Then
                    If Not f.IsOptional Then Throw New MappingException("Map: " & f.Label)
                    Continue For
                End If
                Select Case f.Part
                    Case "recipient"
                        recipient(f.Key) = chosen
                    Case "header"
                        Select Case f.Key
                            Case "text"
                                header = New Dictionary(Of String, Object)(chosen)
                                header("type") = "TEXT"
                            Case "media"
                                header = New Dictionary(Of String, Object)(chosen)
                                header("type") = UCase(template.Header.Type)
                                header("media") = If(mediaMode = "file", "file", "url")
                            Case "filename"
                                If header Is Nothing Then header = New Dictionary(Of String, Object)()
                                header("filename") = chosen
                            Case Else
                                If location Is Nothing Then location = New Dictionary(Of String, Object)()
                                location(f.Key) = chosen
                        End Select
                    Case "body"
                        Dim item As New Dictionary(Of String, Object)()
                        If template.IsNamed Then item("name") = f.Key Else item("index") = Integer.Parse(f.Key, CultureInfo.InvariantCulture)
                        For Each pair In chosen
                            item(pair.Key) = pair.Value
                        Next
                        body.Add(item)
                    Case "buttons"
                        Dim typeIndex = f.Key.Split(":"c)(0).Split("#"c)
                        If typeIndex(0) = "FLOW" Then
                            Dim flow As Dictionary(Of String, Object) = Nothing
                            If Not flows.TryGetValue(typeIndex(1), flow) Then
                                flow = New Dictionary(Of String, Object) From {{"type", "FLOW"}, {"index", Integer.Parse(typeIndex(1), CultureInfo.InvariantCulture)}, {"data", New List(Of Object)()}}
                                flows(typeIndex(1)) = flow
                                buttons.Add(flow)
                            End If
                            Dim data As New Dictionary(Of String, Object) From {{"name", f.Key.Split(":"c)(1)}}
                            For Each pair In chosen
                                data(pair.Key) = pair.Value
                            Next
                            DirectCast(flow("data"), List(Of Object)).Add(data)
                        Else
                            Dim item As New Dictionary(Of String, Object) From {{"type", typeIndex(0)}, {"index", Integer.Parse(typeIndex(1), CultureInfo.InvariantCulture)}}
                            For Each pair In chosen
                                item(pair.Key) = pair.Value
                            Next
                            buttons.Add(item)
                        End If
                End Select
            Next

            If location IsNot Nothing Then header = New Dictionary(Of String, Object) From {{"type", "LOCATION"}, {"location", location}}
            If Not recipient.ContainsKey("name") Then recipient("name") = Nothing
            mapping("header") = header
            mapping("body") = body
            mapping("buttons") = buttons

            setting.Recipient = recipient
            setting.Mapping = mapping
            setting.TemplateName = template.Name
            setting.Language = template.Language
            setting.Category = template.Category
            setting.ParameterFormat = template.ParameterFormat
            setting.AccountName = template.AccountName
            setting.TemplateSnapshotJson = Json.Serialize(template.Raw)
        End Sub
    End Class

End Namespace
