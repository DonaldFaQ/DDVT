# Referenz Eingaberahmen

Quelle: Hybrid → Metadaten-Quellvideo, Stand der Sicherung.
Verbindliche Layoutreferenz für Dateieingabefelder der Verarbeitungsmodule.
Enthält den XAML-Quellausschnitt einschließlich Eingabe, Buttons und Kontur.
Die obere gemeinsame Quellvideo-Eingabe gehört nicht zur Referenz.
Bei Übertragung modulspezifische Funktionen erhalten und UI-Freigabe beachten.

## XAML-Sicherung

`xml
<StackPanel x:Name="HybridMetadataInputPanel" Visibility="{Binding Visibility, ElementName=HybridPanel}" Margin="0,5,0,5"><Grid x:Name="HybridSourceHeaderFrameGrid">
  <Grid.ColumnDefinitions><ColumnDefinition Width="*" /><ColumnDefinition Width="Auto" /></Grid.ColumnDefinitions><Grid.RowDefinitions><RowDefinition Height="Auto" /><RowDefinition Height="Auto" /></Grid.RowDefinitions>
  <local:PositionedSlot Grid.Row="0" Grid.Column="0" Margin="0,5,0,0"><Border BorderThickness="0" Background="Transparent" Margin="0" Padding="0"><StackPanel><TextBlock x:Name="HybridSourceLabel" Style="{StaticResource DdvtFileFieldLabel}" Margin="10,5,5,5" /><local:PositionedSlot Margin="0,0,5,0"><Border Style="{StaticResource DdvtFileInputFrame}" Margin="5,5,0,0" HorizontalAlignment="Stretch" Height="42" CornerRadius="8" BorderThickness="1" Padding="0"><Border.RenderTransform><TranslateTransform X="5" /></Border.RenderTransform><Grid><TextBox x:Name="HybridSource" TextChanged="HybridSourceChanged" Height="40" FontSize="14" Background="{DynamicResource ClearSurface}" Foreground="{DynamicResource TextMain}" BorderThickness="0" Padding="5,0,0,0" VerticalContentAlignment="Center" AllowDrop="True" PreviewDragOver="InjectorFile_PreviewDragOver" PreviewDrop="FileInput_PreviewDrop" /><TextBlock x:Name="HybridMetadataHint" Margin="10,0" VerticalAlignment="Center" IsHitTestVisible="False"><TextBlock.Style><Style TargetType="TextBlock" BasedOn="{StaticResource DdvtPlaceholderTextBase}"><Setter Property="Visibility" Value="Collapsed" /><Style.Triggers><DataTrigger Binding="{Binding Text, ElementName=HybridSource}" Value=""><Setter Property="Visibility" Value="Visible" /></DataTrigger></Style.Triggers></Style></TextBlock.Style></TextBlock></Grid></Border></local:PositionedSlot></StackPanel></Border></local:PositionedSlot>
  <StackPanel Grid.Row="0" Grid.Column="1" Orientation="Horizontal" Margin="0,0,20,0" VerticalAlignment="Bottom" x:Name="HybridMetadataReferenceActions">
   <Button x:Name="HybridBrowse" Click="HybridBrowseClick"  MinWidth="112" Height="40" VerticalAlignment="Top" Padding="0" Margin="0,0,5,0"><Button.RenderTransform><TranslateTransform X="10" /></Button.RenderTransform></Button>
   
   <Button x:Name="HybridBrowseFolder" Click="HybridBrowseFolderClick"  MinWidth="112" Height="40" VerticalAlignment="Top" Padding="0" Margin="5,0,5,0"><Button.RenderTransform><TranslateTransform X="10" /></Button.RenderTransform></Button>
   <local:FileResetButton Target="{Binding ElementName=HybridSource}"  Style="{StaticResource DdvtFileResetButton}" Padding="0" Margin="5,0,0,0" Width="40" Height="40"><local:FileResetButton.RenderTransform><TranslateTransform X="10" /></local:FileResetButton.RenderTransform></local:FileResetButton>
  </StackPanel>
 <Border x:Name="HybridSourceInputFrame" Grid.Row="1" Grid.ColumnSpan="2" Margin="0" Padding="5" Style="{StaticResource DdvtSourceNoticeContainer}" Visibility="Collapsed"><StackPanel>
             <Border Style="{StaticResource DdvtInputWarningBadge}" Visibility="{Binding Visibility, ElementName=HybridSourceWarning}"><TextBlock x:Name="HybridSourceWarning" Style="{StaticResource DdvtSourceWarningsText}" /></Border><Border Style="{StaticResource DdvtInputInfoBadge}" Visibility="{Binding Visibility, ElementName=HybridSourceInfo}"><TextBlock x:Name="HybridSourceInfo" Style="{StaticResource DdvtSourceInfoText}" Visibility="Collapsed" /></Border><StackPanel x:Name="HybridAreaWarnings" /><Border x:Name="HybridSourceDivider" Margin="5,5,15,5" Style="{StaticResource DdvtInputDivider}" Visibility="Collapsed" /><local:PositionedSlot x:Name="HybridSummaryLead"><Border Style="{StaticResource DdvtInputSummaryGroup}"><StackPanel Margin="0" x:Name="HybridSourceSummaryFrame" Visibility="{Binding Visibility, ElementName=HybridSourceSummary}"><TextBlock x:Name="HybridSourceSummary" Visibility="Collapsed" Foreground="{DynamicResource Ui55E6B7}" FontSize="14" TextWrapping="Wrap" Style="{StaticResource DdvtInputSummaryRow}" Margin="0" /><TextBlock x:Name="HybridRpuAreaSummary" Visibility="Collapsed" Foreground="{DynamicResource Ui55E6B7}" FontSize="14" TextWrapping="Wrap" Style="{StaticResource DdvtInputSummaryRow}" /></StackPanel></Border></local:PositionedSlot></StackPanel></Border>
          <local:SteppedInputOutline Grid.Row="0" Grid.RowSpan="2" Grid.ColumnSpan="2" TopInset="-40" TopEdgeOffset="0" Margin="5" HorizontalOutset="0" VerticalOutset="0" StepWithoutBadges="True" RightInset="20" UpperRightOffset="10" LeftInset="5" UpperRightTarget="{Binding ElementName=HybridMetadataReferenceActions}" TargetGrid="{Binding ElementName=HybridSourceHeaderFrameGrid}">
           <local:SteppedInputOutline.Style><Style TargetType="{x:Type local:SteppedInputOutline}" BasedOn="{StaticResource DdvtInputOutlineStyle}"><Setter Property="Margin" Value="0,0,0,0" /></Style></local:SteppedInputOutline.Style>
          </local:SteppedInputOutline></Grid>
</StackPanel>
``r
