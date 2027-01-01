using Radiofrog.Core;
namespace Radiofrog.Win
{
    public sealed class StationHistory : LautfmHistory
    {
        public StationHistory(Engine engine):base(engine,MainWindow.DataDir){}
    }
}
