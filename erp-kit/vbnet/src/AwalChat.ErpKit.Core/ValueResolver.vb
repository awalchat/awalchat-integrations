Imports System.Collections.Generic
Imports System.Globalization

Namespace AwalChat.ErpKit

    ''' <summary>
    ''' The value of one mapped source for a document, formatted.
    '''
    ''' A source spec is a JSON object:
    '''   {"source": "field",  "key": "customer_name"}          ready field of the operation
    '''   {"source": "custom", "key": "contract_no"}            custom field added by the user
    '''   {"source": "fixed",  "value": "شركة النخبة"}          constant
    ''' optional "format": text (default) | money (+ "currency") | number (+ "decimals") | date (+ "pattern",
    ''' tokens yyyy MM dd) | template (+ "pattern" with {value}).
    ''' </summary>
    Public NotInheritable Class ValueResolver

        Private Sub New()
        End Sub

        Public Shared Function Resolve(spec As Dictionary(Of String, Object), document As ErpDocument) As String
            If spec Is Nothing Then Throw New MappingException("A value has no mapping.")
            Dim source = If(Json.GetString(spec, "source"), "field")
            Dim key = Json.GetString(spec, "key")
            Dim raw As String = Nothing

            Select Case source
                Case "fixed"
                    raw = If(Json.GetString(spec, "value"), "")
                Case "custom"
                    If key IsNot Nothing Then document.Custom.TryGetValue(key, raw)
                Case "field"
                    If key IsNot Nothing Then document.Fields.TryGetValue(key, raw)
                Case Else
                    Throw New MappingException("Unknown source: " & source)
            End Select

            If String.IsNullOrWhiteSpace(raw) Then
                Throw New MappingException("No value for " & source & If(key Is Nothing, "", " """ & key & """") & " in document " & document.Id & ".")
            End If
            Return Format(raw, spec)
        End Function

        Public Shared Function Format(raw As String, spec As Dictionary(Of String, Object)) As String
            Dim text = raw.Trim()
            Dim kind = If(Json.GetString(spec, "format"), "text")
            Select Case kind
                Case "text"
                    Return text
                Case "money"
                    Dim amount = Math.Round(ParseDecimal(text), 2, MidpointRounding.AwayFromZero)
                    Dim currency = Json.GetString(spec, "currency")
                    Return amount.ToString("#,##0.00", CultureInfo.InvariantCulture) & If(String.IsNullOrEmpty(currency), "", " " & currency)
                Case "number"
                    Dim decimals = Json.GetInt(spec, "decimals", 0)
                    Dim amount = Math.Round(ParseDecimal(text), decimals, MidpointRounding.AwayFromZero)
                    Return amount.ToString("F" & decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
                Case "date"
                    Dim day As DateTime
                    Dim head = If(text.Length >= 10, text.Substring(0, 10), text)
                    If Not DateTime.TryParseExact(head, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, day) Then
                        If Not DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, day) Then
                            Throw New MappingException("Not a date: " & text)
                        End If
                    End If
                    Dim pattern = If(Json.GetString(spec, "pattern"), "yyyy-MM-dd")
                    Return pattern.Replace("yyyy", day.Year.ToString("0000", CultureInfo.InvariantCulture)) _
                                  .Replace("MM", day.Month.ToString("00", CultureInfo.InvariantCulture)) _
                                  .Replace("dd", day.Day.ToString("00", CultureInfo.InvariantCulture))
                Case "template"
                    Return If(Json.GetString(spec, "pattern"), "{value}").Replace("{value}", text)
                Case Else
                    Throw New MappingException("Unknown format: " & kind)
            End Select
        End Function

        Private Shared Function ParseDecimal(text As String) As Decimal
            Dim value As Decimal
            If Decimal.TryParse(text.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, value) Then Return value
            Throw New MappingException("Not a number: " & text)
        End Function

    End Class

End Namespace
