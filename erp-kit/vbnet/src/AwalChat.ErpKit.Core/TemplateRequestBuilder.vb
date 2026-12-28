Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq

Namespace AwalChat.ErpKit

    ''' <summary>
    ''' Builds the body of POST /v2/w/message/template for one document from the saved setting of its operation.
    ''' One builder for every template type (examples/template-types.json lists them with their expected request).
    '''
    ''' The request always uses the "variables" object:
    '''   header  : {"type":"TEXT","value"} | {"type":"IMAGE|VIDEO|DOCUMENT","source":"url","value","filename"?}
    '''             | {"type":"...","source":"file"} + multipart header_media | {"type":"LOCATION","location":{...}}
    '''   body    : POSITIONAL [{"index","value"}] sorted 1,2,3 (bound by order) | NAMED [{"name","value"}]
    '''   buttons : URL / COPY_CODE {"type","index","name"?,"value"} (name = the listed button's name in NAMED templates)
    '''             FLOW {"type":"FLOW","index","data"?:[{"name","value"}]} (optional)
    ''' AUTHENTICATION templates: only the body code; AwalChat fills the copy-code button from it.
    ''' </summary>
    Public NotInheritable Class TemplateRequestBuilder

        Private Sub New()
        End Sub

        Public Shared Function Build(template As TemplateInfo, setting As TemplateSetting, document As ErpDocument) As Dictionary(Of String, Object)
            Dim mapping = setting.Mapping
            Dim phone = PhoneNormalizer.Normalize(ValueResolver.Resolve(Json.GetObject(setting.Recipient, "phone"), document))
            If phone Is Nothing Then Throw New MappingException("The recipient phone of document " & document.Id & " is not a valid international number.")

            Dim request As New Dictionary(Of String, Object)()
            request("template_name") = template.Name
            request("language") = template.Language
            request("phone") = phone
            Dim nameSpec = Json.GetObject(setting.Recipient, "name")
            If nameSpec IsNot Nothing Then request("name") = ValueResolver.Resolve(nameSpec, document)
            request("phone_number_id") = setting.PhoneNumberId
            If Not String.IsNullOrEmpty(setting.DeliveryMode) Then request("delivery_mode") = setting.DeliveryMode
            request("uuid") = IdempotencyKey(setting.OperationCode, document.Id, phone)

            Dim variables As New Dictionary(Of String, Object)()

            Dim headerSpec = Json.GetObject(mapping, "header")
            If template.Header IsNot Nothing AndAlso headerSpec Is Nothing Then
                Throw New MappingException(template.Name & ": the header needs a mapping.")
            End If
            If headerSpec IsNot Nothing Then variables("header") = BuildHeader(headerSpec, document)

            variables("body") = BuildBody(template, Json.GetList(mapping, "body"), document)

            Dim buttons = BuildButtons(template, Json.GetList(mapping, "buttons"), document)
            If buttons.Count > 0 Then variables("buttons") = buttons

            request("variables") = variables
            Return request
        End Function

        ''' <summary>"{operation}-{document}-{phone}" (64 max): the same document to the same person sends once.</summary>
        Public Shared Function IdempotencyKey(operationCode As String, documentId As String, phone As String) As String
            Dim key = operationCode & "-" & documentId & "-" & phone
            Return If(key.Length > 64, key.Substring(0, 64), key)
        End Function

        ''' <summary>True when the setting uploads the media header as a file (multipart) instead of a link.</summary>
        Public Shared Function UploadsMediaFile(setting As TemplateSetting) As Boolean
            Return String.Equals(Json.GetString(Json.GetObject(setting.Mapping, "header"), "media"), "file", StringComparison.OrdinalIgnoreCase)
        End Function

        Private Shared Function BuildHeader(spec As Dictionary(Of String, Object), document As ErpDocument) As Dictionary(Of String, Object)
            Dim kind = UCase(Json.GetString(spec, "type"))
            Dim header As New Dictionary(Of String, Object)()
            header("type") = kind
            Select Case kind
                Case "TEXT"
                    header("value") = ValueResolver.Resolve(spec, document)
                Case "IMAGE", "VIDEO", "DOCUMENT"
                    If String.Equals(Json.GetString(spec, "media"), "file", StringComparison.OrdinalIgnoreCase) Then
                        header("source") = "file"
                    Else
                        header("source") = "url"
                        header("value") = ValueResolver.Resolve(spec, document)
                    End If
                    Dim fileNameSpec = Json.GetObject(spec, "filename")
                    If fileNameSpec IsNot Nothing Then header("filename") = ValueResolver.Resolve(fileNameSpec, document)
                Case "LOCATION"
                    Dim loc = Json.GetObject(spec, "location")
                    Dim location As New Dictionary(Of String, Object)()
                    location("latitude") = Double.Parse(ValueResolver.Resolve(Json.GetObject(loc, "latitude"), document), CultureInfo.InvariantCulture)
                    location("longitude") = Double.Parse(ValueResolver.Resolve(Json.GetObject(loc, "longitude"), document), CultureInfo.InvariantCulture)
                    For Each key In New String() {"name", "address"}
                        Dim part = Json.GetObject(loc, key)
                        If part IsNot Nothing Then location(key) = ValueResolver.Resolve(part, document)
                    Next
                    header("location") = location
                Case Else
                    Throw New MappingException("Unknown header type: " & kind)
            End Select
            Return header
        End Function

        Private Shared Function BuildBody(template As TemplateInfo, specs As List(Of Object), document As ErpDocument) As List(Of Object)
            Dim body As New List(Of Object)()
            Dim ordered As IEnumerable(Of TemplateVariable) = template.Body
            If Not template.IsNamed Then ordered = template.Body.OrderBy(Function(v) If(v.Index, 0))

            For Each variable In ordered
                Dim spec As Dictionary(Of String, Object) = Nothing
                For Each entry In specs
                    Dim candidate = Json.AsObject(entry)
                    If template.IsNamed Then
                        If String.Equals(Json.GetString(candidate, "name"), variable.Name, StringComparison.Ordinal) Then spec = candidate
                    ElseIf Json.GetInt(candidate, "index", -1) = If(variable.Index, 0) Then
                        spec = candidate
                    End If
                Next
                Dim label = If(template.IsNamed, variable.Name, "{{" & If(variable.Index, 0).ToString(CultureInfo.InvariantCulture) & "}}")
                If spec Is Nothing Then Throw New MappingException(template.Name & ": body variable " & label & " has no mapping.")

                Dim item As New Dictionary(Of String, Object)()
                If template.IsNamed Then
                    item("name") = variable.Name
                Else
                    item("index") = If(variable.Index, 0)
                End If
                item("value") = ValueResolver.Resolve(spec, document)
                body.Add(item)
            Next
            Return body
        End Function

        Private Shared Function BuildButtons(template As TemplateInfo, specs As List(Of Object), document As ErpDocument) As List(Of Object)
            Dim buttons As New List(Of Object)()
            For Each variable In template.Buttons
                Dim kind = UCase(variable.Type)
                ' Defensive: an AUTHENTICATION code button is filled by AwalChat from the body code.
                If template.IsAuthentication AndAlso (kind = "URL" OrElse kind = "COPY_CODE") Then Continue For

                Dim spec As Dictionary(Of String, Object) = Nothing
                For Each item In specs
                    Dim candidate = Json.AsObject(item)
                    If UCase(Json.GetString(candidate, "type")) = kind AndAlso Json.GetInt(candidate, "index", -1) = If(variable.Index, 0) Then spec = candidate
                Next

                If kind = "URL" OrElse kind = "COPY_CODE" Then
                    If spec Is Nothing Then Throw New MappingException(template.Name & ": button " & If(variable.Index, 0).ToString(CultureInfo.InvariantCulture) & " has no mapping.")
                    Dim button As New Dictionary(Of String, Object)()
                    button("type") = kind
                    button("index") = If(variable.Index, 0)
                    ' NAMED templates: AwalChat refuses a URL button value without the button's name.
                    If Not String.IsNullOrEmpty(variable.Name) Then button("name") = variable.Name
                    button("value") = ValueResolver.Resolve(spec, document)
                    buttons.Add(button)
                ElseIf kind = "FLOW" AndAlso spec IsNot Nothing Then
                    Dim button As New Dictionary(Of String, Object)()
                    button("type") = "FLOW"
                    button("index") = If(variable.Index, 0)
                    Dim data = Json.GetList(spec, "data")
                    If data.Count > 0 Then
                        button("data") = data.Select(Function(d) CType(New Dictionary(Of String, Object) From {
                            {"name", Json.GetString(Json.AsObject(d), "name")},
                            {"value", ValueResolver.Resolve(Json.AsObject(d), document)}
                        }, Object)).ToList()
                    End If
                    buttons.Add(button)
                End If
            Next
            Return buttons
        End Function

    End Class

End Namespace
