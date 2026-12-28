Imports System.Collections.Generic
Imports System.Configuration
Imports AwalChat.ErpKit

Namespace AwalChat.ErpKit.WinForms

    ''' <summary>Shared services of the sample app (connection string and document queries come from App.config).</summary>
    Public NotInheritable Class Kit
        Private Sub New()
        End Sub

        Public Shared Property Repository As SettingsRepository
        Public Shared Property Documents As IDocumentSource
        Public Shared Property UserName As String = Environment.UserName

        Public Shared Function Client() As AwalChatClient
            Return New AwalChatClient(Repository.LoadOptions())
        End Function

        Public Shared Function Sender() As AwalChatSender
            Return New AwalChatSender(Repository, Documents, Client())
        End Function
    End Class

    Public Module Startup

        <STAThread>
        Public Sub Main()
            Application.EnableVisualStyles()
            Application.SetCompatibleTextRenderingDefault(False)

            Dim connection = ConfigurationManager.ConnectionStrings("Erp")
            If connection Is Nothing OrElse String.IsNullOrWhiteSpace(connection.ConnectionString) Then
                MessageBox.Show("أضف سلسلة الاتصال ""Erp"" في ملف AwalChat.ErpKit.WinForms.exe.config", "AwalChat", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                Return
            End If

            ' Document queries: appSettings keys "document:<operation_code>" (see SqlDocumentSource).
            Dim queries As New Dictionary(Of String, String)()
            For Each key As String In ConfigurationManager.AppSettings.AllKeys
                If key.StartsWith("document:", StringComparison.OrdinalIgnoreCase) Then queries(key.Substring(9)) = ConfigurationManager.AppSettings(key)
            Next

            Kit.Repository = New SettingsRepository(connection.ConnectionString)
            Kit.Documents = New SqlDocumentSource(connection.ConnectionString, queries)
            Application.Run(New MainForm())
        End Sub

    End Module

End Namespace
