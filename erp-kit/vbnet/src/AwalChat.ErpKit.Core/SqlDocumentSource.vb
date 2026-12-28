Imports System.Collections.Generic
Imports System.Data.SqlClient
Imports System.Globalization

Namespace AwalChat.ErpKit

    ''' <summary>
    ''' A ready IDocumentSource for SQL Server: one SELECT per operation, written by the ERP developer, whose column
    ''' aliases are the operation's ready field keys and whose @id parameter is the document id. Example:
    '''
    '''   sales_invoice:
    '''     SELECT c.Mobile AS customer_phone, c.Name AS customer_name, i.InvoiceNo AS invoice_number,
    '''            CONVERT(char(10), i.InvoiceDate, 23) AS invoice_date, i.NetTotal AS invoice_total,
    '''            i.PdfUrl AS invoice_pdf_url, b.Name AS branch_name
    '''     FROM Invoices i JOIN Customers c ON c.Id = i.CustomerId JOIN Branches b ON b.Id = i.BranchId
    '''     WHERE i.InvoiceNo = @id
    '''
    ''' A column named media_file_path fills ErpDocument.MediaFilePath (media header uploaded as a file).
    ''' </summary>
    Public Class SqlDocumentSource
        Implements IDocumentSource

        Private ReadOnly _connectionString As String
        Private ReadOnly _queries As Dictionary(Of String, String)

        Public Sub New(connectionString As String, queries As Dictionary(Of String, String))
            _connectionString = connectionString
            _queries = New Dictionary(Of String, String)(queries, StringComparer.OrdinalIgnoreCase)
        End Sub

        Public Function Load(operationCode As String, documentId As String) As ErpDocument Implements IDocumentSource.Load
            Dim sql As String = Nothing
            If Not _queries.TryGetValue(operationCode, sql) Then Throw New InvalidOperationException("No document query for operation " & operationCode & ".")
            Using connection As New SqlConnection(_connectionString)
                connection.Open()
                Using command As New SqlCommand(sql, connection)
                    command.Parameters.AddWithValue("@id", documentId)
                    Using reader = command.ExecuteReader()
                        If Not reader.Read() Then Return Nothing
                        Dim document As New ErpDocument With {.Id = documentId}
                        For i = 0 To reader.FieldCount - 1
                            If reader.IsDBNull(i) Then Continue For
                            Dim value = reader.GetValue(i)
                            Dim text = If(TypeOf value Is DateTime, CDate(value).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Convert.ToString(value, CultureInfo.InvariantCulture))
                            If String.Equals(reader.GetName(i), "media_file_path", StringComparison.OrdinalIgnoreCase) Then
                                document.MediaFilePath = text
                            Else
                                document.Fields(reader.GetName(i)) = text
                            End If
                        Next
                        Return document
                    End Using
                End Using
            End Using
        End Function
    End Class

End Namespace
