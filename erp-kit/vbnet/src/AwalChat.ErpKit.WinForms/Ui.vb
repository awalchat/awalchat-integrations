Namespace AwalChat.ErpKit.WinForms

    ''' <summary>Small layout helpers: every screen is built in code (no designer files), right-to-left.</summary>
    Public NotInheritable Class Ui
        Private Sub New()
        End Sub

        Public Shared ReadOnly BaseFont As New Font("Segoe UI", 9.5F)

        Public Shared Sub Prepare(form As Form, title As String, width As Integer, height As Integer)
            form.Text = title
            form.Font = BaseFont
            form.RightToLeft = RightToLeft.Yes
            form.RightToLeftLayout = True
            form.StartPosition = FormStartPosition.CenterParent
            form.ClientSize = New Size(width, height)
            form.MinimumSize = New Size(Math.Min(width, 520), Math.Min(height, 360))
        End Sub

        Public Shared Function Label(text As String, Optional bold As Boolean = False) As Label
            Dim l As New Label With {.Text = text, .AutoSize = True, .Margin = New Padding(4, 8, 4, 4)}
            If bold Then l.Font = New Font(BaseFont, FontStyle.Bold)
            Return l
        End Function

        Public Shared Function Button(text As String, onClick As EventHandler) As Button
            Dim b As New Button With {.Text = text, .AutoSize = True, .Padding = New Padding(8, 2, 8, 2), .Margin = New Padding(4)}
            AddHandler b.Click, onClick
            Return b
        End Function

        Public Shared Function Combo(Optional editable As Boolean = False) As ComboBox
            Return New ComboBox With {.DropDownStyle = If(editable, ComboBoxStyle.DropDown, ComboBoxStyle.DropDownList), .Width = 240, .Margin = New Padding(4)}
        End Function

        Public Shared Function TextBox(Optional width As Integer = 240) As TextBox
            Return New TextBox With {.Width = width, .Margin = New Padding(4)}
        End Function

        ''' <summary>A two-column form grid (label | control) that grows with its rows.</summary>
        Public Shared Function FormGrid() As TableLayoutPanel
            Dim grid As New TableLayoutPanel With {.ColumnCount = 2, .AutoSize = True, .Dock = DockStyle.Top, .Padding = New Padding(8)}
            grid.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
            grid.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
            Return grid
        End Function

        Public Shared Sub AddRow(grid As TableLayoutPanel, caption As String, control As Control)
            grid.RowCount += 1
            grid.Controls.Add(Label(caption), 0, grid.RowCount - 1)
            grid.Controls.Add(control, 1, grid.RowCount - 1)
        End Sub

        Public Shared Function ButtonBar(ParamArray buttons As Control()) As FlowLayoutPanel
            Dim bar As New FlowLayoutPanel With {.Dock = DockStyle.Bottom, .AutoSize = True, .Padding = New Padding(6), .FlowDirection = FlowDirection.LeftToRight}
            bar.Controls.AddRange(buttons)
            Return bar
        End Function

        Public Shared Function Grid() As DataGridView
            Return New DataGridView With {
                .Dock = DockStyle.Fill, .ReadOnly = True, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False,
                .SelectionMode = DataGridViewSelectionMode.FullRowSelect, .MultiSelect = False, .RowHeadersVisible = False,
                .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells, .BackgroundColor = SystemColors.Window
            }
        End Function

        Public Shared Sub ShowError(owner As IWin32Window, ex As Exception)
            MessageBox.Show(owner, ex.Message, "خطأ", MessageBoxButtons.OK, MessageBoxIcon.Error, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading Or MessageBoxOptions.RightAlign)
        End Sub

        Public Shared Sub ShowInfo(owner As IWin32Window, text As String)
            MessageBox.Show(owner, text, "AwalChat", MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading Or MessageBoxOptions.RightAlign)
        End Sub

        ''' <summary>Runs a call with the wait cursor and shows its error (the calls are synchronous).</summary>
        Public Shared Function Busy(owner As Form, action As Action) As Boolean
            owner.Cursor = Cursors.WaitCursor
            Try
                action()
                Return True
            Catch ex As Exception
                ShowError(owner, ex)
                Return False
            Finally
                owner.Cursor = Cursors.Default
            End Try
        End Function
    End Class

End Namespace
