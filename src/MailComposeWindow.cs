using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Dafeiyu
{
    internal sealed class MailComposeWindow : Window
    {
        readonly string sender;
        readonly Func<MailSendMessage, CancellationToken, Task> send;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        readonly TaskCompletionSource<bool> workReview;
        readonly CancellationToken workCancellation;
        readonly Func<bool> workOwnerCurrent;
        readonly List<string> attachmentPaths = new List<string>();
        readonly StackPanel draft = new StackPanel(), review = new StackPanel(), attachments = new StackPanel();
        readonly TextBox to = Ui.Field(), cc = Ui.Field(), bcc = Ui.Field(), subject = Ui.Field(), body = Ui.Field("", true);
        readonly TextBlock heading = Ui.Text("", 20, Ui.PageInk), status = Ui.Text("", 12, Ui.Muted);
        readonly Button preview, edit, confirm, cancel;
        MailSendMessage reviewed;
        bool preparing, sending, sent, closed;

        internal static void ShowDialog(Window owner, string sender, Func<MailSendMessage, CancellationToken, Task> send)
        {
            Window window = new MailComposeWindow(owner, sender, send);
            window.ShowDialog();
        }

        internal static Task<bool> ReviewDraftAsync(Window owner, MailSendMessage message,
            Func<MailSendMessage, CancellationToken, Task> send, CancellationToken cancel, Func<bool> ownerCurrent = null)
        {
            if (owner == null || owner.Dispatcher.HasShutdownStarted)
                throw new MailSendException(TextResources.Get("mailCompose.agentReviewUnavailable"));
            return owner.Dispatcher.InvokeAsync(() => ShowWorkReview(owner, message, send, cancel, ownerCurrent),
                DispatcherPriority.Normal, cancel).Task.Unwrap();
        }

        static Task<bool> ShowWorkReview(Window owner, MailSendMessage message,
            Func<MailSendMessage, CancellationToken, Task> send, CancellationToken cancel, Func<bool> ownerCurrent)
        {
            cancel.ThrowIfCancellationRequested();
            if (!owner.IsVisible || (ownerCurrent != null && !ownerCurrent()))
                throw new MailSendException(TextResources.Get("mailCompose.agentReviewUnavailable"));
            var window = new MailComposeWindow(owner, message.Sender, send, message, cancel, ownerCurrent);
            try
            {
                using (cancel.Register(() => owner.Dispatcher.BeginInvoke(new Action(window.CancelWorkReview))))
                {
                    if (cancel.IsCancellationRequested) window.CancelWorkReview();
                    else ((Window)window).ShowDialog();
                }
            }
            catch
            {
                if (!window.closed) window.Close();
                throw;
            }
            return window.workReview.Task;
        }

        internal MailComposeWindow(Window owner, string sender, Func<MailSendMessage, CancellationToken, Task> send)
            : this(owner, sender, send, null, CancellationToken.None, null)
        {
        }

        MailComposeWindow(Window owner, string sender, Func<MailSendMessage, CancellationToken, Task> send,
            MailSendMessage workMessage, CancellationToken workCancellation, Func<bool> workOwnerCurrent)
        {
            this.sender = sender;
            this.send = send;
            this.workCancellation = workCancellation;
            this.workOwnerCurrent = workOwnerCurrent;
            if (workMessage != null) workReview = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Name = workReview == null ? "MailComposeWindow" : "WorkMailReviewWindow";
            if (owner != null && owner.IsVisible) Owner = owner;
            LocalizedUi.Window(this, () => TextResources.Get("mailCompose.title"), 660, workReview == null ? 680 : 570);
            MinWidth = 350;
            MinHeight = 390;

            var layout = new DockPanel { Margin = new Thickness(24) };
            heading.FontWeight = FontWeights.SemiBold;
            heading.Margin = new Thickness(0, 0, 34, 12);
            DockPanel.SetDock(heading, Dock.Top);
            layout.Children.Add(heading);

            var footer = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            status.Name = "MailComposeStatus";
            status.Margin = new Thickness(0, 0, 0, 7);
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            footer.Children.Add(status);
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            cancel = ActionButton(() => TextResources.Get("common.cancel"), "CancelMailCompose", Close);
            edit = ActionButton(() => TextResources.Get("mailCompose.edit"), "EditReviewedMail", () => ShowDraft(""));
            preview = ActionButton(() => TextResources.Get("mailCompose.preview"), "ReviewMailDraft", async () => await PrepareAsync(), true);
            confirm = ActionButton(() => TextResources.Get("mailCompose.confirm"), "ConfirmMailSend", async () => await SendAsync(), true);
            actions.Children.Add(cancel);
            if (workReview == null)
            {
                actions.Children.Add(edit);
                actions.Children.Add(preview);
            }
            actions.Children.Add(confirm);
            footer.Children.Add(actions);
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);

            review.Name = "MailComposeReview";
            var content = new Grid();
            if (workReview == null)
            {
                BuildDraft();
                content.Children.Add(draft);
            }
            content.Children.Add(review);
            layout.Children.Add(Ui.Scroll(content));
            DialogUi.Apply(this, layout, true);

            Closing += (ignored, args) => { if (sending) args.Cancel = true; };
            Closed += delegate
            {
                closed = true;
                if (!sending)
                {
                    EndLifetime();
                    if (workReview != null)
                    {
                        if (workCancellation.IsCancellationRequested) workReview.TrySetCanceled();
                        else workReview.TrySetResult(false);
                    }
                }
                ClearDraft();
            };
            Loaded += delegate { if (workReview == null) to.Focus(); else cancel.Focus(); };
            if (workReview == null) ShowDraft("");
            else ShowReview(workMessage);
        }

        void CancelWorkReview()
        {
            if (!closed && !sending) Close();
        }

        void EndLifetime()
        {
            lifetime.Cancel();
            lifetime.Dispose();
        }

        void BuildDraft()
        {
            draft.Name = "MailComposeDraft";
            var identity = LocalizedUi.Text(() => TextResources.Get("mailCompose.sender") + "  " + sender, 12, Ui.Muted);
            draft.Children.Add(identity);
            AddField(draft, () => TextResources.Get("mailCompose.to"), "MailDraftTo", to, 4000);

            var copies = new Grid();
            copies.ColumnDefinitions.Add(new ColumnDefinition());
            copies.ColumnDefinitions.Add(new ColumnDefinition());
            var copy = new StackPanel { Margin = new Thickness(0, 0, 5, 0) };
            var blindCopy = new StackPanel { Margin = new Thickness(5, 0, 0, 0) };
            AddField(copy, () => TextResources.Get("mailCompose.cc"), "MailDraftCc", cc, 4000);
            AddField(blindCopy, () => TextResources.Get("mailCompose.bcc"), "MailDraftBcc", bcc, 4000);
            copies.Children.Add(copy);
            Grid.SetColumn(blindCopy, 1);
            copies.Children.Add(blindCopy);
            draft.Children.Add(copies);

            AddField(draft, () => TextResources.Get("mailCompose.subject"), "MailDraftSubject", subject, MailSendMessage.MaximumSubject);
            AddField(draft, () => TextResources.Get("mailCompose.body"), "MailDraftBody", body, MailSendMessage.MaximumBody);
            body.Height = 150;
            draft.Children.Add(Heading(() => TextResources.Get("mailCompose.attachments")));
            var add = ActionButton(() => TextResources.Get("mailCompose.addAttachments"), "AddMailAttachments", PickAttachments);
            add.HorizontalAlignment = HorizontalAlignment.Left;
            draft.Children.Add(add);
            draft.Children.Add(attachments);
        }

        static TextBlock Heading(Func<string> caption)
        {
            var title = LocalizedUi.Text(caption, 12, Ui.PageInk);
            title.FontWeight = FontWeights.SemiBold;
            title.Margin = new Thickness(0, 7, 0, 4);
            return title;
        }

        static void AddField(StackPanel form, Func<string> caption, string name, TextBox field, int maxLength)
        {
            field.Name = name;
            field.MaxLength = maxLength;
            var label = Heading(caption);
            AutomationProperties.SetLabeledBy(field, label);
            LocalizedUi.Automation(field, caption);
            form.Children.Add(label);
            form.Children.Add(field);
        }

        static Button ActionButton(Func<string> caption, string name, Action action, bool primary = false)
        {
            var button = LocalizedUi.Button(caption, primary);
            button.Name = name;
            button.Margin = new Thickness(0, 0, 7, 4);
            button.Click += delegate { action(); };
            return button;
        }

        void PickAttachments()
        {
            var picker = new Microsoft.Win32.OpenFileDialog
            {
                Title = TextResources.Get("mailCompose.addAttachments"),
                Multiselect = true, CheckFileExists = true
            };
            if (picker.ShowDialog(this) != true) return;
            var paths = attachmentPaths.Concat(picker.FileNames).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (paths.Length > MailSendMessage.MaximumAttachments)
            {
                SetStatus(TextResources.Get("mailSend.error.attachmentLimit"));
                return;
            }
            attachmentPaths.Clear();
            attachmentPaths.AddRange(paths);
            RefreshAttachments();
            SetStatus("");
        }

        void RefreshAttachments()
        {
            attachments.Children.Clear();
            foreach (string path in attachmentPaths)
            {
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
                var remove = ActionButton(() => TextResources.Get("mailCompose.removeAttachment"), "RemoveMailAttachment", delegate
                {
                    attachmentPaths.Remove(path);
                    RefreshAttachments();
                });
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                var filename = Ui.Text(Path.GetFileName(path), 12, Ui.PageInk);
                filename.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(filename);
                attachments.Children.Add(row);
            }
        }

        async Task PrepareAsync()
        {
            if (preparing || sending || sent || reviewed != null || closed) return;
            preparing = true;
            UpdateActions();
            SetStatus(TextResources.Get("mailCompose.preparing"));
            try
            {
                var message = await MailSendMessage.CreateAsync(sender, to.Text, cc.Text, bcc.Text,
                    subject.Text, body.Text, attachmentPaths, lifetime.Token);
                if (!closed) ShowReview(message);
            }
            catch (OperationCanceledException) { }
            catch (MailSendException error) { SetStatus(error.Message); }
            catch (Exception) { SetStatus(TextResources.Get("apps.failed")); }
            finally
            {
                preparing = false;
                if (!closed) UpdateActions();
            }
        }

        void ShowReview(MailSendMessage message)
        {
            reviewed = message;
            SetHeading(() => TextResources.Get("mailCompose.reviewTitle"));
            SetStatus("");
            review.Children.Clear();
            var hint = LocalizedUi.Text(() => workReview == null ? TextResources.Get("mailCompose.reviewHint")
                : TextResources.Get("mailCompose.agentReviewHint"), 12, Ui.Muted);
            hint.Margin = new Thickness(0, 0, 0, 10);
            review.Children.Add(hint);

            var summary = new StackPanel();
            AddReviewField(summary, () => TextResources.Get("mailCompose.sender"), message.Sender);
            AddReviewField(summary, () => TextResources.Get("mailCompose.to"), message.To);
            AddReviewField(summary, () => TextResources.Get("mailCompose.cc"), message.Cc);
            AddReviewField(summary, () => TextResources.Get("mailCompose.bcc"), message.Bcc);
            AddReviewField(summary, () => TextResources.Get("mailCompose.subject"), message.Subject);
            AddReviewField(summary, () => TextResources.Get("mailCompose.attachments"), String.Join(Environment.NewLine, message.AttachmentNames));
            var card = Ui.Card(summary);
            card.Padding = new Thickness(12, 8, 12, 8);
            card.Margin = new Thickness(0, 0, 0, 8);
            review.Children.Add(card);
            review.Children.Add(Heading(() => TextResources.Get("mailCompose.body")));
            var copy = Ui.Field(message.Body, true);
            copy.Name = "ReviewedMailBody";
            copy.IsReadOnly = true;
            copy.MinHeight = 90;
            copy.MaxHeight = 250;
            copy.ContextMenu = ChatUi.EditorMenu(copy, true);
            LocalizedUi.Automation(copy, () => TextResources.Get("mailCompose.body"));
            review.Children.Add(copy);
            ShowStage();
            if (workReview == null) edit.Focus();
            else cancel.Focus();
        }

        static void AddReviewField(StackPanel summary, Func<string> caption, string value)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(LocalizedUi.Text(caption, 12, Ui.Muted));
            var detail = LocalizedUi.Text(() => String.IsNullOrEmpty(value) ? TextResources.Get("mailCompose.none") : value, 12, Ui.PageInk);
            Grid.SetColumn(detail, 1);
            row.Children.Add(detail);
            summary.Children.Add(row);
        }

        async Task SendAsync()
        {
            if (reviewed == null || preparing || sending || sent || closed) return;
            if (workReview != null && workCancellation.IsCancellationRequested)
            {
                CancelWorkReview();
                return;
            }
            if (workReview != null && (Owner == null || !Owner.IsVisible || (workOwnerCurrent != null && !workOwnerCurrent())))
            {
                workReview.TrySetException(new MailSendException(TextResources.Get("mailCompose.agentReviewUnavailable")));
                Close();
                return;
            }
            var approved = reviewed;
            sending = true;
            UpdateActions();
            SetStatus(TextResources.Get("mailCompose.sending"));
            Exception failure = null;
            try
            {
                await send(approved, lifetime.Token);
                sent = true;
            }
            catch (MailSendException error) { failure = error; }
            catch (GmailAppException error) { failure = error; }
            catch (PersonalMailException error) { failure = error; }
            catch (Exception) { failure = new MailSendException(TextResources.Get("mailSend.error.unknown")); }
            finally
            {
                sending = false;
                if (closed) lifetime.Dispose();
            }

            if (workReview != null)
            {
                if (failure == null) workReview.TrySetResult(true);
                else workReview.TrySetException(failure);
                if (!closed) Close();
                return;
            }
            if (closed) return;
            if (sent)
            {
                ClearDraft();
                SetStatus(TextResources.Get("mailCompose.sent"));
                ShowStage();
                cancel.Focus();
            }
            else ShowDraft(failure.Message);
        }

        void ShowDraft(string feedback)
        {
            reviewed = null;
            review.Children.Clear();
            SetHeading(() => TextResources.Get("mailCompose.title"));
            SetStatus(feedback);
            ShowStage();
            if (IsLoaded) to.Focus();
        }

        void ShowStage()
        {
            draft.Visibility = workReview == null && reviewed == null && !sent ? Visibility.Visible : Visibility.Collapsed;
            review.Visibility = reviewed != null && !sent ? Visibility.Visible : Visibility.Collapsed;
            edit.Visibility = workReview == null ? review.Visibility : Visibility.Collapsed;
            confirm.Visibility = review.Visibility;
            preview.Visibility = draft.Visibility;
            LocalizedUi.Set(cancel, "Content", () => workReview != null ? TextResources.Get("agent.work.deny")
                : sent ? TextResources.Get("common.close") : TextResources.Get("common.cancel"));
            UpdateActions();
        }

        void UpdateActions()
        {
            draft.IsEnabled = preview.IsEnabled = !preparing;
            cancel.IsEnabled = edit.IsEnabled = confirm.IsEnabled = !sending;
        }

        void SetHeading(Func<string> caption)
        {
            LocalizedUi.Set(heading, "Text", caption);
            LocalizedUi.Set(this, "Title", caption);
        }

        void SetStatus(string text)
        {
            if (closed) return;
            status.Text = text ?? "";
            status.Visibility = String.IsNullOrEmpty(status.Text) ? Visibility.Collapsed : Visibility.Visible;
        }

        void ClearDraft()
        {
            reviewed = null;
            to.Clear();
            cc.Clear();
            bcc.Clear();
            subject.Clear();
            body.Clear();
            attachmentPaths.Clear();
            attachments.Children.Clear();
            review.Children.Clear();
        }
    }
}
