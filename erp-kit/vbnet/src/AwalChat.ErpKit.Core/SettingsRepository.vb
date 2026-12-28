Imports System.Collections.Generic
Imports System.Data
Imports System.Data.SqlClient
Imports System.Security.Cryptography
Imports System.Text

Namespace AwalChat.ErpKit

    ''' <summary>One row of AwalChatSendLog.</summary>
    Public Class SendLogEntry
        Public Property Id As Long
        Public Property OperationCode As String
        Public Property DocumentId As String
        Public Property BranchId As String
        Public Property RecipientPhone As String
        Public Property SettingId As Integer?
        Public Property Method As String = "template"
        Public Property Uuid As String
        ''' <summary>pending | sent | duplicate | failed | skipped</summary>
        Public Property Status As String
        Public Property HttpStatus As Integer?
        Public Property Wamid As String
        Public Property CorrelationId As String
        Public Property ErrorCode As String
        Public Property ErrorMessage As String
        Public Property Attempts As Integer
        Public Property CreatedAt As DateTime
    End Class

    ''' <summary>Reads and writes the kit tables (sql/awalchat_erpkit.sql) in the ERP's SQL Server database.</summary>
    Public Class SettingsRepository

        Private ReadOnly _connectionString As String

        Public Sub New(connectionString As String)
            _connectionString = connectionString
        End Sub

        Private Function Open() As SqlConnection
            Dim connection As New SqlConnection(_connectionString)
            connection.Open()
            Return connection
        End Function

        Private Shared Function Param(command As SqlCommand, name As String, value As Object) As SqlParameter
            Return command.Parameters.AddWithValue(name, If(value Is Nothing, CObj(DBNull.Value), value))
        End Function

        Private Shared Function Text(reader As IDataRecord, name As String) As String
            Dim ordinal = reader.GetOrdinal(name)
            Return If(reader.IsDBNull(ordinal), Nothing, Convert.ToString(reader.GetValue(ordinal)))
        End Function

        ' ---------------------------------------------------------------- connection (secrets encrypted with DPAPI)

        Public Function LoadOptions() As AwalChatOptions
            Using connection = Open(), command As New SqlCommand("SELECT BaseUrl, AuthMode, SecretsBlob FROM dbo.AwalChatConnection WHERE Id = 1", connection)
                Using reader = command.ExecuteReader()
                    If Not reader.Read() Then Return New AwalChatOptions()
                    Dim options As New AwalChatOptions With {
                        .BaseUrl = Text(reader, "BaseUrl"),
                        .Mode = If(Text(reader, "AuthMode") = "hmac", AuthMode.Hmac, AuthMode.ApiKey)
                    }
                    If Not reader.IsDBNull(2) Then
                        Dim secrets = Json.ParseObject(Encoding.UTF8.GetString(ProtectedData.Unprotect(DirectCast(reader.GetValue(2), Byte()), Nothing, DataProtectionScope.LocalMachine)))
                        options.ApiKey = Json.GetString(secrets, "api_key")
                        options.Domain = Json.GetString(secrets, "domain")
                        options.ClientId = Json.GetString(secrets, "client_id")
                        options.HmacSecret = Json.GetString(secrets, "hmac_secret")
                    End If
                    Return options
                End Using
            End Using
        End Function

        Public Sub SaveOptions(options As AwalChatOptions)
            Dim secrets As New Dictionary(Of String, Object) From {
                {"api_key", options.ApiKey}, {"domain", options.Domain}, {"client_id", options.ClientId}, {"hmac_secret", options.HmacSecret}
            }
            Dim blob = ProtectedData.Protect(Encoding.UTF8.GetBytes(Json.Serialize(secrets)), Nothing, DataProtectionScope.LocalMachine)
            Using connection = Open(), command As New SqlCommand(
                "MERGE dbo.AwalChatConnection AS t USING (SELECT 1 AS Id) AS s ON t.Id = s.Id " &
                "WHEN MATCHED THEN UPDATE SET BaseUrl = @url, AuthMode = @mode, SecretsBlob = @blob, UpdatedAt = SYSUTCDATETIME() " &
                "WHEN NOT MATCHED THEN INSERT (Id, BaseUrl, AuthMode, SecretsBlob) VALUES (1, @url, @mode, @blob);", connection)
                Param(command, "@url", options.BaseUrl)
                Param(command, "@mode", If(options.Mode = AuthMode.Hmac, "hmac", "api_key"))
                command.Parameters.Add("@blob", SqlDbType.VarBinary, -1).Value = blob
                command.ExecuteNonQuery()
            End Using
        End Sub

        ' ---------------------------------------------------------------- operations and ready fields

        Public Function LoadOperations() As List(Of OperationDefinition)
            Dim operations As New List(Of OperationDefinition)()
            Dim byCode As New Dictionary(Of String, OperationDefinition)(StringComparer.OrdinalIgnoreCase)
            Using connection = Open()
                Using command As New SqlCommand("SELECT Code, Name FROM dbo.AwalChatOperations ORDER BY SortOrder, Code", connection), reader = command.ExecuteReader()
                    While reader.Read()
                        Dim op As New OperationDefinition With {.Code = Text(reader, "Code"), .Name = Text(reader, "Name")}
                        operations.Add(op)
                        byCode(op.Code) = op
                    End While
                End Using
                Using command As New SqlCommand("SELECT OperationCode, FieldKey, Label FROM dbo.AwalChatOperationFields ORDER BY OperationCode, SortOrder", connection), reader = command.ExecuteReader()
                    While reader.Read()
                        Dim op As OperationDefinition = Nothing
                        If byCode.TryGetValue(Text(reader, "OperationCode"), op) Then
                            op.Fields.Add(New OperationField With {.Key = Text(reader, "FieldKey"), .Label = Text(reader, "Label")})
                        End If
                    End While
                End Using
            End Using
            Return operations
        End Function

        ' ---------------------------------------------------------------- method 1 settings

        Public Function LoadSettings(Optional operationCode As String = Nothing) As List(Of TemplateSetting)
            Dim settings As New List(Of TemplateSetting)()
            Using connection = Open(), command As New SqlCommand(
                "SELECT * FROM dbo.AwalChatTemplateSettings WHERE (@op IS NULL OR OperationCode = @op) ORDER BY OperationCode, BranchKey, RecipientType", connection)
                Param(command, "@op", operationCode)
                Using reader = command.ExecuteReader()
                    While reader.Read()
                        settings.Add(New TemplateSetting With {
                            .Id = CInt(reader("Id")),
                            .OperationCode = Text(reader, "OperationCode"),
                            .BranchId = Text(reader, "BranchId"),
                            .RecipientType = Text(reader, "RecipientType"),
                            .IsEnabled = CBool(reader("IsEnabled")),
                            .TemplateName = Text(reader, "TemplateName"),
                            .Language = Text(reader, "Language"),
                            .Category = Text(reader, "Category"),
                            .ParameterFormat = Text(reader, "ParameterFormat"),
                            .AccountName = Text(reader, "AccountName"),
                            .PhoneNumberId = Text(reader, "PhoneNumberId"),
                            .LinePhone = Text(reader, "LinePhone"),
                            .DeliveryMode = Text(reader, "DeliveryMode"),
                            .Recipient = If(Json.ParseObject(Text(reader, "RecipientJson")), New Dictionary(Of String, Object)()),
                            .Mapping = If(Json.ParseObject(Text(reader, "MappingJson")), New Dictionary(Of String, Object)()),
                            .TemplateSnapshotJson = Text(reader, "TemplateSnapshotJson")
                        })
                    End While
                End Using
            End Using
            Return settings
        End Function

        ''' <summary>Insert or update (by Id). The unique key (operation, branch, recipient) refuses a second setting for the same case.</summary>
        Public Function SaveSetting(setting As TemplateSetting, userName As String) As Integer
            Dim sql As String
            If setting.Id = 0 Then
                sql = "INSERT INTO dbo.AwalChatTemplateSettings (OperationCode, BranchId, RecipientType, IsEnabled, TemplateName, Language, Category, ParameterFormat, AccountName, PhoneNumberId, LinePhone, DeliveryMode, RecipientJson, MappingJson, TemplateSnapshotJson, UpdatedBy) " &
                      "OUTPUT INSERTED.Id VALUES (@op, @branch, @recipient, @enabled, @name, @lang, @cat, @fmt, @account, @pnid, @phone, @mode, @rjson, @mjson, @snap, @user)"
            Else
                sql = "UPDATE dbo.AwalChatTemplateSettings SET OperationCode=@op, BranchId=@branch, RecipientType=@recipient, IsEnabled=@enabled, TemplateName=@name, Language=@lang, Category=@cat, ParameterFormat=@fmt, AccountName=@account, PhoneNumberId=@pnid, LinePhone=@phone, DeliveryMode=@mode, RecipientJson=@rjson, MappingJson=@mjson, TemplateSnapshotJson=@snap, UpdatedBy=@user, UpdatedAt=SYSUTCDATETIME() " &
                      "OUTPUT INSERTED.Id WHERE Id=@id"
            End If
            Using connection = Open(), command As New SqlCommand(sql, connection)
                Param(command, "@id", setting.Id)
                Param(command, "@op", setting.OperationCode)
                Param(command, "@branch", If(String.IsNullOrEmpty(setting.BranchId), Nothing, setting.BranchId))
                Param(command, "@recipient", setting.RecipientType)
                Param(command, "@enabled", setting.IsEnabled)
                Param(command, "@name", setting.TemplateName)
                Param(command, "@lang", setting.Language)
                Param(command, "@cat", setting.Category)
                Param(command, "@fmt", setting.ParameterFormat)
                Param(command, "@account", setting.AccountName)
                Param(command, "@pnid", setting.PhoneNumberId)
                Param(command, "@phone", setting.LinePhone)
                Param(command, "@mode", setting.DeliveryMode)
                Param(command, "@rjson", Json.Serialize(setting.Recipient))
                Param(command, "@mjson", Json.Serialize(setting.Mapping))
                Param(command, "@snap", setting.TemplateSnapshotJson)
                Param(command, "@user", userName)
                setting.Id = CInt(command.ExecuteScalar())
                Return setting.Id
            End Using
        End Function

        Public Sub SetSettingEnabled(id As Integer, enabled As Boolean)
            Using connection = Open(), command As New SqlCommand("UPDATE dbo.AwalChatTemplateSettings SET IsEnabled=@e, UpdatedAt=SYSUTCDATETIME() WHERE Id=@id", connection)
                Param(command, "@e", enabled)
                Param(command, "@id", id)
                command.ExecuteNonQuery()
            End Using
        End Sub

        Public Sub DeleteSetting(id As Integer)
            Using connection = Open(), command As New SqlCommand("DELETE FROM dbo.AwalChatTemplateSettings WHERE Id=@id", connection)
                Param(command, "@id", id)
                command.ExecuteNonQuery()
            End Using
        End Sub

        ' ---------------------------------------------------------------- custom fields

        Public Function LoadCustomFields(Optional operationCode As String = Nothing) As List(Of CustomFieldDefinition)
            Dim fields As New List(Of CustomFieldDefinition)()
            Using connection = Open(), command As New SqlCommand(
                "SELECT * FROM dbo.AwalChatCustomFields WHERE @op IS NULL OR OperationCode IS NULL OR OperationCode = @op ORDER BY Label", connection)
                Param(command, "@op", operationCode)
                Using reader = command.ExecuteReader()
                    While reader.Read()
                        fields.Add(New CustomFieldDefinition With {
                            .Id = CInt(reader("Id")), .Key = Text(reader, "FieldKey"), .Label = Text(reader, "Label"),
                            .OperationCode = Text(reader, "OperationCode"), .SourceKind = Text(reader, "SourceKind"),
                            .SourcePath = Text(reader, "SourcePath"), .Format = Text(reader, "Format"), .FormatPattern = Text(reader, "FormatPattern")
                        })
                    End While
                End Using
            End Using
            Return fields
        End Function

        Public Sub SaveCustomField(field As CustomFieldDefinition)
            Dim sql = If(field.Id = 0,
                "INSERT INTO dbo.AwalChatCustomFields (FieldKey, Label, OperationCode, SourceKind, SourcePath, Format, FormatPattern) VALUES (@key, @label, @op, @kind, @path, @fmt, @pattern)",
                "UPDATE dbo.AwalChatCustomFields SET FieldKey=@key, Label=@label, OperationCode=@op, SourceKind=@kind, SourcePath=@path, Format=@fmt, FormatPattern=@pattern WHERE Id=@id")
            Using connection = Open(), command As New SqlCommand(sql, connection)
                Param(command, "@id", field.Id)
                Param(command, "@key", field.Key)
                Param(command, "@label", field.Label)
                Param(command, "@op", If(String.IsNullOrEmpty(field.OperationCode), Nothing, field.OperationCode))
                Param(command, "@kind", field.SourceKind)
                Param(command, "@path", field.SourcePath)
                Param(command, "@fmt", field.Format)
                Param(command, "@pattern", field.FormatPattern)
                command.ExecuteNonQuery()
            End Using
        End Sub

        Public Sub DeleteCustomField(id As Integer)
            Using connection = Open(), command As New SqlCommand("DELETE FROM dbo.AwalChatCustomFields WHERE Id=@id", connection)
                Param(command, "@id", id)
                command.ExecuteNonQuery()
            End Using
        End Sub

        ''' <summary>Value of an sql custom field: SourcePath is a SELECT returning one value; @name parameters come from the document fields.</summary>
        Public Function ReadSqlValue(selectSql As String, document As ErpDocument) As String
            Using connection = Open(), command As New SqlCommand(selectSql, connection)
                For Each match As System.Text.RegularExpressions.Match In System.Text.RegularExpressions.Regex.Matches(selectSql, "@(\w+)")
                    Dim name = match.Groups(1).Value
                    If command.Parameters.Contains("@" & name) Then Continue For
                    Dim value As String = Nothing
                    If Not document.Fields.TryGetValue(name, value) Then document.Custom.TryGetValue(name, value)
                    Param(command, "@" & name, value)
                Next
                Dim result = command.ExecuteScalar()
                Return If(result Is Nothing OrElse result Is DBNull.Value, Nothing, Convert.ToString(result, Globalization.CultureInfo.InvariantCulture))
            End Using
        End Function

        ' ---------------------------------------------------------------- send log

        Public Function FindLog(operationCode As String, documentId As String, phone As String) As SendLogEntry
            Using connection = Open(), command As New SqlCommand(
                "SELECT * FROM dbo.AwalChatSendLog WHERE OperationCode=@op AND DocumentId=@doc AND RecipientPhone=@phone", connection)
                Param(command, "@op", operationCode)
                Param(command, "@doc", documentId)
                Param(command, "@phone", phone)
                Using reader = command.ExecuteReader()
                    If reader.Read() Then Return ReadLog(reader)
                End Using
            End Using
            Return Nothing
        End Function

        Public Function LoadLog(Optional top As Integer = 200) As List(Of SendLogEntry)
            Dim rows As New List(Of SendLogEntry)()
            Using connection = Open(), command As New SqlCommand("SELECT TOP (@top) * FROM dbo.AwalChatSendLog ORDER BY Id DESC", connection)
                Param(command, "@top", top)
                Using reader = command.ExecuteReader()
                    While reader.Read()
                        rows.Add(ReadLog(reader))
                    End While
                End Using
            End Using
            Return rows
        End Function

        ''' <summary>Insert or update the row of (operation, document, phone).</summary>
        Public Sub SaveLog(entry As SendLogEntry)
            Using connection = Open(), command As New SqlCommand(
                "MERGE dbo.AwalChatSendLog AS t USING (SELECT @op AS OperationCode, @doc AS DocumentId, @phone AS RecipientPhone) AS s " &
                "ON t.OperationCode = s.OperationCode AND t.DocumentId = s.DocumentId AND t.RecipientPhone = s.RecipientPhone " &
                "WHEN MATCHED THEN UPDATE SET BranchId=@branch, SettingId=@setting, Method=@method, Uuid=@uuid, Status=@status, HttpStatus=@http, Wamid=@wamid, CorrelationId=@corr, ErrorCode=@code, ErrorMessage=@msg, Attempts=@attempts, UpdatedAt=SYSUTCDATETIME() " &
                "WHEN NOT MATCHED THEN INSERT (OperationCode, DocumentId, RecipientPhone, BranchId, SettingId, Method, Uuid, Status, HttpStatus, Wamid, CorrelationId, ErrorCode, ErrorMessage, Attempts) " &
                "VALUES (@op, @doc, @phone, @branch, @setting, @method, @uuid, @status, @http, @wamid, @corr, @code, @msg, @attempts);", connection)
                Param(command, "@op", entry.OperationCode)
                Param(command, "@doc", entry.DocumentId)
                Param(command, "@phone", entry.RecipientPhone)
                Param(command, "@branch", entry.BranchId)
                Param(command, "@setting", entry.SettingId)
                Param(command, "@method", entry.Method)
                Param(command, "@uuid", entry.Uuid)
                Param(command, "@status", entry.Status)
                Param(command, "@http", entry.HttpStatus)
                Param(command, "@wamid", entry.Wamid)
                Param(command, "@corr", entry.CorrelationId)
                Param(command, "@code", entry.ErrorCode)
                Param(command, "@msg", If(entry.ErrorMessage IsNot Nothing AndAlso entry.ErrorMessage.Length > 1000, entry.ErrorMessage.Substring(0, 1000), entry.ErrorMessage))
                Param(command, "@attempts", entry.Attempts)
                command.ExecuteNonQuery()
            End Using
        End Sub

        Private Shared Function ReadLog(reader As IDataRecord) As SendLogEntry
            Return New SendLogEntry With {
                .Id = CLng(reader("Id")), .OperationCode = Text(reader, "OperationCode"), .DocumentId = Text(reader, "DocumentId"),
                .BranchId = Text(reader, "BranchId"), .RecipientPhone = Text(reader, "RecipientPhone"),
                .SettingId = If(reader("SettingId") Is DBNull.Value, CType(Nothing, Integer?), CInt(reader("SettingId"))),
                .Method = Text(reader, "Method"), .Uuid = Text(reader, "Uuid"), .Status = Text(reader, "Status"),
                .HttpStatus = If(reader("HttpStatus") Is DBNull.Value, CType(Nothing, Integer?), CInt(reader("HttpStatus"))),
                .Wamid = Text(reader, "Wamid"), .CorrelationId = Text(reader, "CorrelationId"), .ErrorCode = Text(reader, "ErrorCode"),
                .ErrorMessage = Text(reader, "ErrorMessage"), .Attempts = CInt(reader("Attempts")), .CreatedAt = CDate(reader("CreatedAt"))
            }
        End Function

        ' ---------------------------------------------------------------- method 2 routes

        Public Function FindInvoiceRoute(operationCode As String, branchId As String) As String
            Using connection = Open(), command As New SqlCommand(
                "SELECT TOP 1 IntegrationUuid FROM dbo.AwalChatInvoiceRoutes WHERE OperationCode=@op AND (BranchId=@branch OR BranchId IS NULL) ORDER BY CASE WHEN BranchId IS NULL THEN 1 ELSE 0 END", connection)
                Param(command, "@op", operationCode)
                Param(command, "@branch", branchId)
                Dim result = command.ExecuteScalar()
                Return If(result Is Nothing OrElse result Is DBNull.Value, Nothing, CStr(result))
            End Using
        End Function

    End Class

End Namespace
