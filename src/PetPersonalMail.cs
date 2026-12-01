namespace Dafeiyu
{
    public sealed partial class PetWindow
    {
        PersonalMailService qqMail;
        PersonalMailService netEaseMail;

        internal PersonalMailService QQMail
        {
            get { return qqMail ?? (qqMail = new PersonalMailService(Store.DirectoryPath, PersonalMailProvider.QQ, DataMaintenance)); }
        }

        internal PersonalMailService NetEaseMail
        {
            get { return netEaseMail ?? (netEaseMail = new PersonalMailService(Store.DirectoryPath, PersonalMailProvider.NetEase, DataMaintenance)); }
        }

        void DisposePersonalMail()
        {
            if (qqMail != null) qqMail.Dispose();
            if (netEaseMail != null) netEaseMail.Dispose();
        }
    }
}
