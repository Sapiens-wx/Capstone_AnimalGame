using System;
using System.Globalization;
using AnimalGame.Animals;
using AnimalGame.RobotMap;
using UnityEngine;

namespace AnimalGame.Save
{
    public enum SavedPhotoEffect { Basic, InstantFilm, DamagedPrime }

    [Serializable]
    public sealed class AnimalPhotoRecord
    {
        private const string ObservationCameraId = "wildlife-observation-post";
        private const int RecognitionPerCapture = 5;

        public string id, sourceId, displayName, scientificName, regionName;
        public AnimalSpecies species;
        public long capturedTicks;
        public Vector2 mapPosition;
        public Vector3 playerPosition;
        public float altitude, latitude, longitude;
        public bool hasHeight, hasCoordinates, sent;
        public string cameraId, cameraName, renderSetId, shaderName;
        public int renderVersion, seed, recognitionValue;
        public Rect crop;
        public float saturation, basicSaturation;
        public SavedPhotoEffect effect;
        public InstantFilmSettings instantFilm;
        public DamagedPrimeSettings damagedPrime;
        public DateTime CapturedAt => new DateTime(capturedTicks);
        internal bool IsObservationPost => cameraId == ObservationCameraId;
        internal Vector2 CapturePoint => hasCoordinates ? new Vector2(longitude, latitude) : mapPosition;
        internal string CaptureLocation => hasCoordinates
            ? $"{Mathf.Abs(latitude).ToString("F5", CultureInfo.InvariantCulture)}° {(latitude < 0 ? "S" : "N")} / {Mathf.Abs(longitude).ToString("F5", CultureInfo.InvariantCulture)}° {(longitude < 0 ? "W" : "E")}"
            : $"Coordinates ({mapPosition.x:0.0}, {mapPosition.y:0.0})";

        internal static AnimalPhotoRecord CaptureObservationPost(AnimalPhoto photo, AnimalSpecies species,
            Vector2 location, bool geographic) =>
            ObservationPost(Guid.NewGuid().ToString("N"), AnimalArchiveAssets.Active.SourceId(photo.Source), species,
                SaveSystem.CurrentGameTime.Ticks, location, geographic, photo.Crop, photo.Saturation, false);

        internal static AnimalPhotoRecord ObservationPost(string id, string sourceId, AnimalSpecies species,
            long capturedTicks, Vector2 location, bool geographic, Rect crop, float saturation, bool sent)
        {
            var record = new AnimalPhotoRecord
            {
                id = id, sourceId = sourceId, species = species, capturedTicks = capturedTicks, cameraId = ObservationCameraId,
                crop = crop, saturation = saturation, sent = sent, hasCoordinates = geographic,
                recognitionValue = RecognitionPerCapture
            };
            if (species != AnimalSpecies.Unknown) record.IdentifyObservation(species);
            if (geographic) { record.longitude = location.x; record.latitude = location.y; }
            else record.mapPosition = location;
            return record;
        }

        internal void IdentifyObservation(AnimalSpecies animal)
        {
            var info = AnimalInfoLibrary.Active.GetPhotoLibrary(animal);
            species = animal;
            displayName = info.DisplayName;
            scientificName = info.ScientificName;
            regionName = info.RegionName;
        }

        public static AnimalPhotoRecord Capture(PhotoResultSnapshot result)
        {
            var photo = result.Photo;
            var render = photo.RenderSnapshot;
            var record = new AnimalPhotoRecord {
                id = Guid.NewGuid().ToString("N"),
                sourceId = AnimalArchiveAssets.Active.SourceId(photo.Source),
                species = result.Species, displayName = result.DisplayName,
                scientificName = result.ScientificName, regionName = result.RegionName,
                capturedTicks = result.CapturedAt.Ticks, mapPosition = result.MapPositionMeters,
                playerPosition = result.PlayerPosition, altitude = result.HeightMeters,
                latitude = result.Latitude, longitude = result.Longitude,
                hasHeight = result.HasHeight, hasCoordinates = result.HasGeographicCoordinates,
                cameraId = photo.CaptureSettings.CameraId, cameraName = photo.CaptureSettings.CameraName,
                crop = photo.Crop, saturation = photo.Saturation,
                renderSetId = render.SetId, renderVersion = render.Version, seed = render.Seed,
                recognitionValue = RecognitionPerCapture
            };
            switch (render)
            {
                case BasicPhotoRenderSnapshot basic:
                    record.effect = SavedPhotoEffect.Basic; record.basicSaturation = basic.Saturation;
                    record.shaderName = "AnimalGame/Photos/AnimalPhotoProcess";
                    break;
                case InstantFilmPhotoRenderSnapshot film:
                    record.effect = SavedPhotoEffect.InstantFilm; record.instantFilm = film.Settings;
                    record.shaderName = "AnimalGame/Photos/InstantFilm";
                    break;
                case DamagedPrimePhotoRenderSnapshot damaged:
                    record.effect = SavedPhotoEffect.DamagedPrime; record.damagedPrime = damaged.Settings;
                    record.shaderName = "AnimalGame/Photos/DamagedPrime";
                    break;
                default: throw new NotSupportedException(render.GetType().FullName);
            }
            return record;
        }

        public AnimalPhoto RestorePhoto()
        {
            if (IsObservationPost) return new AnimalPhoto(AnimalArchiveAssets.Active.Source(sourceId), crop, saturation);

            PhotoRenderSnapshot render;
            switch (effect)
            {
                case SavedPhotoEffect.Basic: render = new BasicPhotoRenderSnapshot(renderSetId, renderVersion, seed, basicSaturation); break;
                case SavedPhotoEffect.InstantFilm: render = new InstantFilmPhotoRenderSnapshot(renderSetId, renderVersion, seed, instantFilm); break;
                case SavedPhotoEffect.DamagedPrime: render = new DamagedPrimePhotoRenderSnapshot(renderSetId, renderVersion, seed, damagedPrime); break;
                default: throw new NotSupportedException(effect.ToString());
            }
            return new AnimalPhoto(AnimalArchiveAssets.Active.Source(sourceId), crop, saturation,
                new PhotoCaptureSettings(cameraId, cameraName, render));
        }
    }
}
