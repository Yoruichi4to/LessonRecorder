namespace LessonRecorder.Models
{
    /// <summary>
    /// Заголовок группы в списке (например «Просрочено», «Записаны»).
    /// </summary>
    public class ListHeader
    {
        public string Title { get; set; }

        public int Count { get; set; }

        /// <summary>normal | danger | success | muted</summary>
        public string Kind { get; set; } = "normal";

        public bool IsDanger => Kind == "danger";

        public bool IsSuccess => Kind == "success";

        public bool IsAccent => Kind == "accent";
    }
}
