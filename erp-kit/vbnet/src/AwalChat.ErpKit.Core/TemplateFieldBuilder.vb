Imports System.Collections.Generic
Imports System.Globalization

Namespace AwalChat.ErpKit

    ''' <summary>One row of the setting screen: a value of the template to map to a source.</summary>
    Public Class MappingField
        ''' <summary>header | body | buttons | recipient</summary>
        Public Property Part As String
        ''' <summary>header: text/media/filename/latitude/longitude/name/address; body: index or name; buttons: TYPE#index; recipient: phone/name</summary>
        Public Property Key As String
        Public Property Label As String
        Public Property Example As String
        Public Property IsOptional As Boolean
        ''' <summary>The template variable behind the row (Nothing for recipient and location parts).</summary>
        Public Property Variable As TemplateVariable
    End Class

    ''' <summary>
    ''' The rows the setting screen generates when the user picks a template (same idea as AwalChat's
    ''' Settings > Integrations > ERP setting editor).
    ''' - AUTHENTICATION: one row, the code. The copy-code button is filled by AwalChat from it (not shown).
    ''' - A marketing COPY_CODE button (coupon) is its own value: shown.
    ''' - Static buttons (quick reply, call, static link) need nothing: not shown.
    ''' </summary>
    Public NotInheritable Class TemplateFieldBuilder

        Private Sub New()
        End Sub

        Public Shared Function Fields(template As TemplateInfo, recipientType As String) As List(Of MappingField)
            Dim rows As New List(Of MappingField)()
            Dim who = If(recipientType = "employee", "الموظف", "العميل")
            rows.Add(New MappingField With {.Part = "recipient", .Key = "phone", .Label = "جوال " & who})
            If Not template.IsAuthentication Then
                rows.Add(New MappingField With {.Part = "recipient", .Key = "name", .Label = "اسم " & who & " (لجهة الاتصال)", .IsOptional = True})
            End If

            Dim header = template.Header
            If header IsNot Nothing Then
                Select Case UCase(header.Type)
                    Case "TEXT"
                        rows.Add(New MappingField With {.Part = "header", .Key = "text", .Label = "متغير الرأس", .Example = header.Example, .Variable = header})
                    Case "IMAGE", "VIDEO", "DOCUMENT"
                        Dim kind = If(UCase(header.Type) = "IMAGE", "الصورة", If(UCase(header.Type) = "VIDEO", "الفيديو", "المستند"))
                        rows.Add(New MappingField With {.Part = "header", .Key = "media", .Label = "رابط " & kind & " (أو ملف)", .Variable = header})
                        If UCase(header.Type) = "DOCUMENT" Then
                            rows.Add(New MappingField With {.Part = "header", .Key = "filename", .Label = "اسم الملف الظاهر", .IsOptional = True, .Variable = header})
                        End If
                    Case "LOCATION"
                        rows.Add(New MappingField With {.Part = "header", .Key = "latitude", .Label = "خط العرض"})
                        rows.Add(New MappingField With {.Part = "header", .Key = "longitude", .Label = "خط الطول"})
                        rows.Add(New MappingField With {.Part = "header", .Key = "name", .Label = "اسم المكان", .IsOptional = True})
                        rows.Add(New MappingField With {.Part = "header", .Key = "address", .Label = "العنوان", .IsOptional = True})
                End Select
            End If

            For Each variable In template.Body
                If template.IsNamed Then
                    rows.Add(New MappingField With {.Part = "body", .Key = variable.Name, .Label = "{{" & variable.Name & "}}", .Example = variable.Example, .Variable = variable})
                Else
                    Dim index = If(variable.Index, 0).ToString(CultureInfo.InvariantCulture)
                    Dim label = If(template.IsAuthentication, "رمز التحقق", "{{" & index & "}}")
                    rows.Add(New MappingField With {.Part = "body", .Key = index, .Label = label, .Example = variable.Example, .Variable = variable})
                End If
            Next

            For Each variable In template.Buttons
                Dim kind = UCase(variable.Type)
                Dim index = If(variable.Index, 0).ToString(CultureInfo.InvariantCulture)
                If template.IsAuthentication AndAlso (kind = "URL" OrElse kind = "COPY_CODE") Then Continue For
                Select Case kind
                    Case "URL"
                        rows.Add(New MappingField With {.Part = "buttons", .Key = "URL#" & index, .Label = "لاحقة رابط الزر " & index, .Example = variable.Example, .Variable = variable})
                    Case "COPY_CODE"
                        rows.Add(New MappingField With {.Part = "buttons", .Key = "COPY_CODE#" & index, .Label = "الكوبون (حتى 20 حرفًا)", .Example = variable.Example, .Variable = variable})
                    Case "FLOW"
                        For Each field In variable.FlowFields
                            rows.Add(New MappingField With {.Part = "buttons", .Key = "FLOW#" & index & ":" & field, .Label = "بيانات النموذج: " & field, .IsOptional = True, .Variable = variable})
                        Next
                End Select
            Next
            Return rows
        End Function

    End Class

End Namespace
