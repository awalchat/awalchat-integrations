Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports System.Web.Script.Serialization

Namespace AwalChat.ErpKit

    ''' <summary>
    ''' Small JSON helper on JavaScriptSerializer (in .NET Framework, no NuGet).
    ''' Objects are Dictionary(Of String, Object) (insertion order kept), arrays are Object() or List(Of Object).
    ''' </summary>
    Public NotInheritable Class Json

        Private Sub New()
        End Sub

        Private Shared Function NewSerializer() As JavaScriptSerializer
            Dim serializer As New JavaScriptSerializer()
            serializer.MaxJsonLength = Integer.MaxValue
            serializer.RecursionLimit = 256
            Return serializer
        End Function

        Public Shared Function Parse(text As String) As Object
            If String.IsNullOrWhiteSpace(text) Then Return Nothing
            Return NewSerializer().DeserializeObject(text)
        End Function

        Public Shared Function ParseObject(text As String) As Dictionary(Of String, Object)
            Return AsObject(Parse(text))
        End Function

        Public Shared Function Serialize(value As Object) As String
            Return NewSerializer().Serialize(value)
        End Function

        ''' <summary>The value as an object (Dictionary), or Nothing.</summary>
        Public Shared Function AsObject(value As Object) As Dictionary(Of String, Object)
            Return TryCast(value, Dictionary(Of String, Object))
        End Function

        ''' <summary>The value as a list (empty when it is not an array).</summary>
        Public Shared Function AsList(value As Object) As List(Of Object)
            Dim items As New List(Of Object)()
            Dim enumerable = TryCast(value, System.Collections.IEnumerable)
            If enumerable Is Nothing OrElse TypeOf value Is String OrElse TypeOf value Is Dictionary(Of String, Object) Then Return items
            For Each item As Object In enumerable
                items.Add(item)
            Next
            Return items
        End Function

        Public Shared Function GetValue(obj As Dictionary(Of String, Object), key As String) As Object
            If obj Is Nothing Then Return Nothing
            Dim value As Object = Nothing
            If obj.TryGetValue(key, value) Then Return value
            Return Nothing
        End Function

        Public Shared Function GetString(obj As Dictionary(Of String, Object), key As String) As String
            Dim value = GetValue(obj, key)
            If value Is Nothing Then Return Nothing
            Return Convert.ToString(value, CultureInfo.InvariantCulture)
        End Function

        Public Shared Function GetObject(obj As Dictionary(Of String, Object), key As String) As Dictionary(Of String, Object)
            Return AsObject(GetValue(obj, key))
        End Function

        Public Shared Function GetList(obj As Dictionary(Of String, Object), key As String) As List(Of Object)
            Return AsList(GetValue(obj, key))
        End Function

        Public Shared Function GetInt(obj As Dictionary(Of String, Object), key As String, fallback As Integer) As Integer
            Dim value = GetValue(obj, key)
            If value Is Nothing Then Return fallback
            Dim result As Integer
            If Integer.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, result) Then Return result
            Return fallback
        End Function

        Public Shared Function GetBool(obj As Dictionary(Of String, Object), key As String) As Boolean
            Dim value = GetValue(obj, key)
            If TypeOf value Is Boolean Then Return CBool(value)
            Return String.Equals(Convert.ToString(value, CultureInfo.InvariantCulture), "true", StringComparison.OrdinalIgnoreCase)
        End Function

        ''' <summary>
        ''' Canonical text of a JSON value: object keys sorted, numbers in invariant form. Two values with the same
        ''' content give the same text whatever their key order (used by the tests to compare requests).
        ''' </summary>
        Public Shared Function Canonical(value As Object) As String
            Return Serialize(Normalize(value))
        End Function

        Private Shared Function Normalize(value As Object) As Object
            Dim obj = AsObject(value)
            If obj IsNot Nothing Then
                Dim sorted As New SortedDictionary(Of String, Object)(StringComparer.Ordinal)
                For Each pair In obj
                    sorted(pair.Key) = Normalize(pair.Value)
                Next
                Dim ordered As New Dictionary(Of String, Object)()
                For Each pair In sorted
                    ordered(pair.Key) = pair.Value
                Next
                Return ordered
            End If
            If TypeOf value Is String OrElse value Is Nothing OrElse TypeOf value Is Boolean Then Return value
            If TypeOf value Is Double OrElse TypeOf value Is Decimal OrElse TypeOf value Is Single Then
                Return Convert.ToDecimal(value, CultureInfo.InvariantCulture)
            End If
            If TypeOf value Is Integer OrElse TypeOf value Is Long OrElse TypeOf value Is Short Then
                Return Convert.ToDecimal(value, CultureInfo.InvariantCulture)
            End If
            If TypeOf value Is System.Collections.IEnumerable Then
                Return AsList(value).Select(Function(item) Normalize(item)).ToList()
            End If
            Return value
        End Function

    End Class

End Namespace
